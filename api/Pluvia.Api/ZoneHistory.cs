using System.Text.Json;

namespace Pluvia.Api;

public sealed record ZoneSample(ScenarioInput Parameters, bool[] Affected);
public sealed record ZoneHistory(string Territory_version, string Engine_version, int[] Shape,
    int[][] Bounds, ZoneSample[] Scenarios, string[]? Labels = null, int[][]? Cells = null)
{
    private static readonly string[] Names =
        ["Noroeste", "Norte", "Noreste", "Oeste", "Centro", "Este", "Suroeste", "Sur", "Sureste"];

    // Report polygons only change the displayed summary. Both engines store a full-domain maximum.
    private static string Key(ScenarioInput input) =>
        JsonDefaults.Encode(input with { Territory = null, Prefer_ml = null, Report_polygon = null });

    public object Rank(Database database, Account account, CancellationToken cancellation)
    {
        var seen = new HashSet<string>();
        var names = Labels ?? Names;
        var counts = new int[names.Length];
        foreach (var sample in Scenarios)
        {
            if (!seen.Add(Key(sample.Parameters))) continue;
            for (int i = 0; i < counts.Length; i++)
                if (sample.Affected[i]) counts[i]++;
        }
        int referenceCount = seen.Count;
        using var db = database.Open();
        using var query = db.CreateCommand();
        query.CommandText = """
            SELECT s.parameters, json_extract(r.payload, '$.maximum_mm')
            FROM simulations s JOIN results r ON r.simulation_id = s.id
            WHERE s.status = 'completed' AND (s.owner_id = $owner OR $admin = 1)
              AND json_extract(r.payload, '$.territory_version') = $territory
              AND json_extract(r.payload, '$.engine_version') = $engine
              AND json_extract(r.payload, '$.motor') = 'simulator'
            ORDER BY s.created_at DESC, s.id
            """;
        query.Parameters.AddWithValue("$owner", account.Id);
        query.Parameters.AddWithValue("$admin", account.Role == "admin" ? 1 : 0);
        query.Parameters.AddWithValue("$territory", Territory_version);
        query.Parameters.AddWithValue("$engine", Engine_version);
        using var reader = query.ExecuteReader();
        while (reader.Read())
        {
            cancellation.ThrowIfCancellationRequested();
            var input = JsonSerializer.Deserialize<ScenarioInput>(reader.GetString(0), JsonDefaults.Options)!;
            var key = Key(input);
            if (seen.Contains(key) || reader.IsDBNull(1)) continue;
            var peaks = JsonSerializer.Deserialize<double[][]>(reader.GetString(1));
            if (peaks?.Length != Shape[0] || peaks.Any(r => r?.Length != Shape[1])) continue;
            for (int i = 0; i < counts.Length; i++)
            {
                if (Cells is not null)
                {
                    var cells = Cells[i];
                    int affected = cells.Count(index => peaks[index / Shape[1]][index % Shape[1]] >= 50);
                    if (affected * 10 >= cells.Length) counts[i]++;
                    continue;
                }
                var b = Bounds[i];
                int wet = 0;
                for (int r = b[0]; r < b[1]; r++)
                    for (int c = b[2]; c < b[3]; c++)
                        if (peaks[r][c] >= 50) wet++;
                if (wet * 10 >= (b[1] - b[0]) * (b[3] - b[2])) counts[i]++;
            }
            seen.Add(key);
        }
        var zones = names.Select((name, i) => new { name, affected = counts[i] })
            .OrderByDescending(zone => zone.affected);
        return new { total = seen.Count, reference = referenceCount, saved = seen.Count - referenceCount, zones };
    }
}
