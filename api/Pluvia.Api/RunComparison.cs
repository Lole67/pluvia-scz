using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pluvia.Api;

public record ComparedRun(string Run_id, double[][] Maximum_mm, double Mean_mm, double Area_ge50_ha, string Motor, string Engine_version);
public record ComparisonResponse(ComparedRun A, ComparedRun B, double[][] Delta_mm, double Mean_delta_mm,
    double Area_ge50_delta_ha, double Report_ha, double[][] Report_weights, double Cell_m,
    string Territory_version, string Index_version, string Motor, string Engine_version);

internal static class RunComparison
{
    public static ComparisonResponse Create(string idA, JsonObject a, string idB, JsonObject b, JsonObject manifest, bool contrastModels = false)
    {
        var territory = SharedText(a, b, "territory_version", "versión territorial");
        if (territory != manifest["version"]!.GetValue<string>())
            throw new ApiError(409, "La malla de estas ejecuciones pertenece a otra versión del territorio.");
        var index = SharedText(a, b, "index_version", "versión del índice y su escala");
        string motor, engine;
        if (contrastModels)
        {
            if ((string?)a["motor"] != "simulator" || (string?)b["motor"] != "ml")
                throw new ApiError(409, "Elegí una simulación física en A y una estimación ML en B.");
            var inputsA = a["scenario"]?.DeepClone() as JsonObject;
            var inputsB = b["scenario"]?.DeepClone() as JsonObject;
            inputsA?.Remove("prefer_ml"); inputsB?.Remove("prefer_ml");
            if (inputsA is null || !JsonNode.DeepEquals(inputsA, inputsB))
                throw new ApiError(409, "El diagnóstico requiere los mismos parámetros, intervención y área de reporte.");
            if (string.IsNullOrWhiteSpace((string?)a["engine_version"]) || string.IsNullOrWhiteSpace((string?)b["engine_version"]))
                throw new ApiError(409, "Falta la versión de uno de los motores.");
            motor = "ml"; engine = (string)b["engine_version"]!;
        }
        else
        {
            motor = SharedText(a, b, "motor", "motor utilizado");
            if (motor is not ("simulator" or "ml")) throw new ApiError(409, "Motor desconocido.");
            engine = SharedText(a, b, "engine_version", "versión del motor");
        }
        var rows = manifest["shape"]![0]!.GetValue<int>();
        var cols = manifest["shape"]![1]!.GetValue<int>();
        var cell = manifest["cell_m"]!.GetValue<double>();
        var left = Matrix(a, "maximum_mm", rows, cols);
        var right = Matrix(b, "maximum_mm", rows, cols);
        var weights = Matrix(a, "report_weights", rows, cols);
        var weightsB = Matrix(b, "report_weights", rows, cols);
        var delta = new double[rows][];
        double total = 0, sumA = 0, sumB = 0, highA = 0, highB = 0;
        bool fractional = false;
        for (int r = 0; r < rows; r++)
        {
            delta[r] = new double[cols];
            for (int c = 0; c < cols; c++)
            {
                double w = weights[r][c], v = weightsB[r][c];
                if (w > 1 || v > 1 || (w == 0) != (v == 0) || Math.Abs(w - v) > 1e-9)
                    throw new ApiError(409, "Las áreas de reporte o sus fracciones por celda son incompatibles.");
                fractional |= w > 0 && w < 1;
                double x = left[r][c], y = right[r][c];
                delta[r][c] = y - x;
                total += w;
                sumA += w * x;
                sumB += w * y;
                if (x >= 50) highA += w;
                if (y >= 50) highB += w;
            }
        }
        if (total <= 0) throw new ApiError(409, "El área de reporte está vacía.");
        if (fractional && !SamePolygon(a["scenario"]?["report_polygon"] as JsonArray, b["scenario"]?["report_polygon"] as JsonArray))
            throw new ApiError(409, "Los polígonos de reporte no coinciden en las celdas parciales.");
        double ha = cell * cell / 10000;
        var first = new ComparedRun(idA, left, sumA / total, highA * ha, (string)a["motor"]!, (string)a["engine_version"]!);
        var second = new ComparedRun(idB, right, sumB / total, highB * ha, (string)b["motor"]!, (string)b["engine_version"]!);
        return new(first, second, delta, second.Mean_mm - first.Mean_mm, second.Area_ge50_ha - first.Area_ge50_ha,
            total * ha, weights, cell, territory, index, motor, engine);
    }

    private static string SharedText(JsonObject a, JsonObject b, string key, string label)
    {
        if (a[key] is not JsonValue value || !value.TryGetValue<string>(out var text) || string.IsNullOrWhiteSpace(text) || !JsonNode.DeepEquals(a[key], b[key]))
            throw new ApiError(409, $"Dato ausente o distinto entre las ejecuciones: {label}.");
        return text;
    }

    private static double[][] Matrix(JsonObject run, string key, int rows, int cols)
    {
        try
        {
            var grid = run[key]?.Deserialize<double[][]>();
            if (grid?.Length == rows && grid.All(row => row?.Length == cols && row.All(v => double.IsFinite(v) && v >= 0)))
                return grid;
        }
        catch (JsonException) { }
        var layer = key == "maximum_mm" ? "acumulación máxima (mm)" : "fracciones del área de reporte";
        throw new ApiError(409, $"La matriz de {layer} está incompleta o es incompatible con la malla.");
    }

    private static bool SamePolygon(JsonArray? a, JsonArray? b)
    {
        if (a is null || b is null || a.Count < 3 || a.Count != b.Count) return false;
        // A ring can start at any vertex and run in either direction.
        int n = a.Count;
        for (int start = 0; start < n; start++)
        {
            if (!JsonNode.DeepEquals(a[0], b[start])) continue;
            bool forward = true, reverse = true;
            for (int i = 1; i < n; i++)
            {
                forward &= JsonNode.DeepEquals(a[i], b[(start + i) % n]);
                reverse &= JsonNode.DeepEquals(a[i], b[(start - i + n) % n]);
            }
            if (forward || reverse) return true;
        }
        return false;
    }
}
