using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Pluvia.Api.Data;
using Pluvia.Api.Entities;

namespace Pluvia.Api;

public sealed class SimulationService(PluviaDbContext database, PythonEngine engine, Territories territories)
{
    private IQueryable<ScenarioEntity> VisibleScenarios(Account user) => database.Scenarios.Include(s => s.Origin).Where(s => s.OwnerId == user.Id || user.Role == "admin");
    private static ScenarioResponse ScenarioDto(ScenarioEntity s) => new(s.Id, s.Name, s.OwnerId, JsonSerializer.Deserialize<ScenarioInput>(s.Parameters, JsonDefaults.Options)!, s.CreatedAt, s.UpdatedAt,
        s.Origin?.SourceId, s.Origin is null ? null : JsonNode.Parse(s.Origin.Changes)!.AsObject());
    private static JsonObject ParameterChanges(string original, string copy)
    {
        var before = JsonNode.Parse(original)!.AsObject();
        var after = JsonNode.Parse(copy)!.AsObject();
        before["prefer_ml"] ??= false;
        after["prefer_ml"] ??= false;
        var changes = new JsonObject();
        foreach (var key in before.Select(p => p.Key).Union(after.Select(p => p.Key)))
        {
            if (!JsonNode.DeepEquals(before[key], after[key]))
                changes[key] = new JsonObject { ["from"] = before[key]?.DeepClone(), ["to"] = after[key]?.DeepClone() };
        }
        return changes;
    }
    private async Task<ScenarioEntity> FindScenario(Account user, string id, CancellationToken cancellation = default) =>
        await VisibleScenarios(user).SingleOrDefaultAsync(s => s.Id == id, cancellation) ?? throw new ApiError(404, "Escenario no encontrado.");
    public async Task<List<ScenarioResponse>> Scenarios(Account user, CancellationToken cancellation = default, string? territory = null) =>
        (await VisibleScenarios(user).AsNoTracking().Where(s => territory == null || (PluviaDbContext.JsonText(s.Parameters, "$.territory") ?? Territories.Pilot) == territory).OrderByDescending(s => s.UpdatedAt).Take(100).ToListAsync(cancellation)).Select(ScenarioDto).ToList();
    public async Task<ScenarioResponse> GetScenario(Account user, string id, CancellationToken cancellation = default) => ScenarioDto(await FindScenario(user, id, cancellation));
    public async Task<ScenarioResponse> SaveScenario(Account user, ScenarioRequest request, string? id = null, CancellationToken cancellation = default)
    {
        if (request.Parameters is null || string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 100) throw new ApiError(400, "Indica un nombre de hasta 100 caracteres y los parámetros.");
        request.Parameters.Validate(territories.Get(request.Parameters.Territory).Manifest);
        var name = request.Name.Trim();
        var parameters = JsonDefaults.Encode(request.Parameters);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellation);
        if (id is not null)
        {
            var existing = await FindScenario(user, id, cancellation);
            if (request.Source_scenario_id is not null || existing.Name != name || ParameterChanges(existing.Parameters, parameters).Count > 0)
                throw new ApiError(409, "La configuración guardada es inmutable. Crea una copia con POST /api/scenarios y source_scenario_id.");
            return ScenarioDto(existing);
        }
        var now = DateTime.UtcNow.ToString("O");
        var scenario = new ScenarioEntity { Id = Guid.NewGuid().ToString("N"), OwnerId = user.Id, CreatedAt = now, UpdatedAt = now, Name = name, Parameters = parameters };
        if (request.Source_scenario_id is not null)
        {
            var source = await FindScenario(user, request.Source_scenario_id, cancellation);
            scenario.Origin = new ScenarioOriginEntity { SourceId = source.Id, Changes = ParameterChanges(source.Parameters, parameters).ToJsonString() };
        }
        database.Scenarios.Add(scenario);
        await database.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
        return ScenarioDto(scenario);
    }
    public async Task DeleteScenario(Account user, string id, CancellationToken cancellation = default)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellation);
        var scenario = await FindScenario(user, id, cancellation);
        if (await database.Simulations.AnyAsync(s => s.ScenarioId == id, cancellation))
            throw new ApiError(409, "Este escenario tiene simulaciones. Se conserva para mantener el historial.");
        if (await database.Set<ScenarioOriginEntity>().AnyAsync(o => o.SourceId == id, cancellation))
            throw new ApiError(409, "Este escenario es origen de una copia. Se conserva para consultar sus cambios.");
        database.Scenarios.Remove(scenario);
        await database.SaveChangesAsync(cancellation);
        await transaction.CommitAsync(cancellation);
    }
    private static async Task<List<SimulationResponse>> ListRuns(IQueryable<SimulationEntity> query, Account user, CancellationToken cancellation = default)
    {
        var rows = await query.OrderByDescending(s => s.CreatedAt).Take(100)
            .Select(s => new { s.Id, s.ScenarioId, s.CreatedAt, s.Parameters, s.Status, s.Error,
                Username = s.Owner == null ? null : s.Owner.Username, Name = s.Scenario == null ? null : s.Scenario.Name,
                Elapsed = s.Result == null ? null : PluviaDbContext.JsonNumber(s.Result.Payload, "$.elapsed_s") })
            .ToListAsync(cancellation);
        return rows.Select(s => new SimulationResponse(s.Id, s.ScenarioId, s.CreatedAt,
            JsonSerializer.Deserialize<ScenarioInput>(s.Parameters, JsonDefaults.Options)!, s.Status, s.Error,
            user.Role == "admin" ? s.Username ?? "Sin propietario" : null, s.Elapsed ?? 0, s.Name)).ToList();
    }
    private IQueryable<SimulationEntity> VisibleRuns(Account user) => database.Simulations.AsNoTracking().Include(s => s.Owner).Include(s => s.Scenario).Include(s => s.Result).Where(s => s.OwnerId == user.Id || user.Role == "admin");
    public async Task<List<SimulationResponse>> Related(Account user, string id, CancellationToken cancellation = default)
    {
        await FindScenario(user, id, cancellation);
        return await ListRuns(VisibleRuns(user).Where(s => s.ScenarioId == id), user, cancellation);
    }
    public async Task<JsonObject> Run(Account user, ScenarioInput? input, string? scenarioId, CancellationToken cancellation)
    {
        // Keep the scenario snapshot and its new execution consistent with concurrent edits/deletes.
        var id = Guid.NewGuid().ToString("N"); var created = DateTime.UtcNow.ToString("O");
        var execution = new SimulationEntity();
        await using (var transaction = await database.Database.BeginTransactionAsync(cancellation))
        {
            if (scenarioId is not null) input = (await GetScenario(user, scenarioId, cancellation)).Parameters;
            if (input is null) throw new ApiError(400, "Faltan los parámetros.");
            input.Validate(territories.Get(input.Territory).Manifest);
            execution = new SimulationEntity { Id = id, ScenarioId = scenarioId, OwnerId = user.Id, CreatedAt = created, Parameters = JsonDefaults.Encode(input), Status = "running" };
            database.Simulations.Add(execution);
            await database.SaveChangesAsync(cancellation);
            await transaction.CommitAsync(cancellation);
        }
        try
        {
            var manifest = territories.Get(input!.Territory).Manifest;
            var watch = Stopwatch.StartNew(); var data = await engine.Call(new { scenario = input }, cancellation); watch.Stop();
            data["run_id"] = id; data["scenario_id"] = scenarioId; data["owner_id"] = user.Id; data["owner_username"] = user.Username;
            data["created_at"] = created; data["scenario"] = JsonSerializer.SerializeToNode(input, JsonDefaults.Options); data["elapsed_s"] = watch.Elapsed.TotalSeconds;
            data["territory_version"] = manifest["version"]!.DeepClone();  data["index_version"] = "max-mm-linear-100-v1";
            data["rain_pattern"] = input!.Rain_profile is null ? "constant" : "series"; data["boundary"] = "closed"; data["mobility_m2_s"] = 20; data["window"] = "duración de lluvia; sin recesión"; data["seed"] = null; data["area"] = input.Report_polygon is not null ? "polígono de reporte" : "reporte predeterminado de " + manifest["report_area_km2"] + " km²";
            data["sources"] = manifest["sources"]!.DeepClone(); data["warnings"] = manifest["warnings"]!.DeepClone(); ValidateResult(data, manifest);
            execution.Status = "completed";
            database.Results.Add(new ResultEntity { SimulationId = id, Payload = data.ToJsonString() });
            await database.SaveChangesAsync(cancellation);
            return data;
        }
        catch (Exception)
        {
            // A cancelled request must still leave an auditable failed execution.
            database.ChangeTracker.Clear();
            await database.Simulations.Where(s => s.Id == id).ExecuteUpdateAsync(set => set.SetProperty(s => s.Status, "failed").SetProperty(s => s.Error, "El cálculo no se completó. Puedes volver a intentarlo."));
            throw;
        }
    }
    public async Task<object> History(Account user, bool warnings, string? status = null, string? territory = null)
    {
        if (status is not null && status is not ("running" or "completed" or "failed")) throw new ApiError(400, "Estado inválido.");
        var query = VisibleRuns(user).Where(s => status == null || s.Status == status);
        if (territory != null)
            query = query.Where(s => (PluviaDbContext.JsonText(s.Parameters, "$.territory") ?? Territories.Pilot) == territory);
        var runs = await ListRuns(query, user);
        if (!warnings) return runs;
        var skipped = user.Role == "admin" ? await database.Metadata.AsNoTracking().SingleOrDefaultAsync(m => m.Key == "legacy_skipped_files") : null;
        return new HistoryResponse(runs, skipped is null ? new JsonArray() : JsonNode.Parse(skipped.Value)!);
    }
    private static readonly string[] SummaryFields = { "run_id", "scenario_id", "created_at", "scenario", "motor", "engine_version", "territory_version", "index_version", "elapsed_s", "summary" };
    public static JsonObject Summarize(JsonObject run)
    {
        var summary = new JsonObject { ["status"] = "completed" };
        foreach (var key in SummaryFields)
            if (run.TryGetPropertyValue(key, out var value)) summary[key] = value?.DeepClone();
        return summary;
    }
    public async Task<object> Get(Account user, string id, string? view = null)
    {
        if (view is not (null or "summary" or "full")) throw new ApiError(400, "Selecciona summary o full.");
        var execution = await VisibleRuns(user).SingleOrDefaultAsync(s => s.Id == id) ?? throw new ApiError(404, "Ejecución no encontrada.");
        if (view == "summary" && execution.Result is not null)
        {
            using var payload = JsonDocument.Parse(execution.Result.Payload);
            var summary = new JsonObject { ["status"] = execution.Status };
            foreach (var key in SummaryFields)
                if (payload.RootElement.TryGetProperty(key, out var value))
                    summary[key] = JsonNode.Parse(value.GetRawText());
            return summary;
        }
        if (execution.Result is not null) return JsonNode.Parse(execution.Result.Payload)!;
        return new { run_id = id, status = execution.Status, error = execution.Error, scenario = JsonNode.Parse(execution.Parameters) };
    }
    public async Task<byte[]> Report(Account user, string id, CancellationToken cancellation)
    {
        var row = await VisibleRuns(user).SingleOrDefaultAsync(s => s.Id == id, cancellation)
            ?? throw new ApiError(404, "Ejecución no disponible.");
        if (row.Status != "completed" || row.Result is null) throw new ApiError(409, "La ejecución no tiene resultado.");
        var run = JsonNode.Parse(row.Result.Payload)!.AsObject();
        if (run["report_weights"] is null || run["summary"]?["report_km2"] is null)
            throw new ApiError(409, "El historial no conserva el área efectiva necesaria para este informe.");
        var response = await engine.Call(new { operation = "report", run, name = row.Scenario?.Name }, cancellation);
        return Convert.FromBase64String(response["pdf"]!.GetValue<string>());
    }

    public async Task<ComparisonResponse> Compare(Account user, string a, string b, CancellationToken cancellation, bool contrastModels = false)
    {
        var runs = await VisibleRuns(user).Where(s => s.Id == a || s.Id == b)
            .Select(s => new { s.Id, s.Status, Payload = s.Result == null ? null : s.Result.Payload })
            .ToDictionaryAsync(s => s.Id, cancellation);
        if (!runs.TryGetValue(a, out var left) || !runs.TryGetValue(b, out var right))
            throw new ApiError(404, "Una de las ejecuciones no está disponible.");
        if (left.Status != "completed" || right.Status != "completed" || left.Payload is null || right.Payload is null)
            throw new ApiError(409, "Selecciona dos ejecuciones completadas con resultados guardados.");
        var first = JsonNode.Parse(left.Payload)!.AsObject();
        var manifest = territories.Get(first["scenario"]?["territory"]?.GetValue<string>()).Manifest;
        return RunComparison.Create(a, first, b, JsonNode.Parse(right.Payload)!.AsObject(), manifest, contrastModels);
    }
    public static void ValidateResult(JsonObject data, JsonObject? manifest = null)
    {
        if (!Guid.TryParseExact(data["run_id"]!.GetValue<string>(), "N", out _)) throw new ApiError(400, "Identificador inválido.");
        if (data["owner_id"] is not null) _ = data["owner_id"]!.GetValue<long>();
        var config = data["scenario"]!.Deserialize<ScenarioInput>(JsonDefaults.Options)!; config.Validate(manifest);
        _ = DateTimeOffset.Parse(data["created_at"]!.GetValue<string>());
        foreach (var key in new[] { "territory_version", "engine_version", "index_version" }) if (string.IsNullOrWhiteSpace(data[key]!.GetValue<string>())) throw new ApiError(400, "Versión ausente.");
        var ml = data["motor"]?.GetValue<string>() == "ml";
        foreach (var key in ml ? new[] { "maximum_mm", "index" } : new[] { "maximum_mm", "final_mm", "index" })
        { var matrix = data[key]!.AsArray(); if (matrix.Count != (manifest?["shape"]?[0]?.GetValue<int>() ?? 24) || matrix.Any(r => r!.AsArray().Count != (manifest?["shape"]?[1]?.GetValue<int>() ?? 24) || r.AsArray().Any(v => !double.IsFinite(v!.GetValue<double>())))) throw new ApiError(400, "Matriz de resultado inválida."); }
        foreach (var key in new[] { "max_mm", "mean_index" }) if (!double.IsFinite(data["summary"]![key]!.GetValue<double>())) throw new ApiError(400, "Resumen inválido.");
        if (!double.IsFinite(data["elapsed_s"]!.GetValue<double>()) || data["elapsed_s"]!.GetValue<double>() < 0 || (!ml && data["ledger"]!.AsArray().Count == 0)) throw new ApiError(400, "Resultado incompleto.");
        if (!ml && !double.IsFinite(data["tolerance_m3"]!.GetValue<double>())) throw new ApiError(400, "Tolerancia inválida.");
        foreach (var key in new[] { "baja", "media", "alta", "muy_alta" })
            if (!double.IsFinite(data["summary"]!["category_area_km2"]![key]!.GetValue<double>())) throw new ApiError(400, "Categoría inválida.");
        if (ml) return;
        foreach (var key in new[] { "rain_m3", "infiltration_m3", "drainage_m3", "stored_m3", "residual_m3" })
            if (!double.IsFinite(data["ledger"]!.AsArray().Last()![key]!.GetValue<double>())) throw new ApiError(400, "Balance inválido.");
    }
}
