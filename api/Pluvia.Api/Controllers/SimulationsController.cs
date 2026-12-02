using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json.Nodes;

namespace Pluvia.Api.Controllers;

[ApiController]
[Tags("Simulaciones e historial")]
[ProducesResponseType<ErrorResponse>(401, "application/json")]
[ProducesResponseType<ErrorResponse>(400, "application/json")]
public sealed class SimulationsController(SimulationService service) : ControllerBase
{
    private Account UserAccount => AccountsService.Current(HttpContext);

    [Produces("application/json")]
    [HttpPost("api/scenarios/{id}/simulate")]
    [ProducesResponseType<JsonObject>(201)]
    [ProducesResponseType<ErrorResponse>(404, "application/json")]
    public async Task<IActionResult> SimulateSaved(string id, [FromQuery, RegularExpression("^(summary|full)$")] string? view) => CreatedResult(view, await service.Run(UserAccount, null, id, HttpContext.RequestAborted));

    [Produces("application/json")]
    [HttpPost("api/simulate")]
    [ProducesResponseType<JsonObject>(201)]
    public async Task<IActionResult> Simulate(ScenarioInput input, [FromQuery, RegularExpression("^(summary|full)$")] string? view) => CreatedResult(view, await service.Run(UserAccount, input, null, HttpContext.RequestAborted));

    [Produces("application/json")]
    [HttpPost("api/runs")]
    [ProducesResponseType<JsonObject>(201)]
    public async Task<IActionResult> Create(SimulationRequest input, [FromQuery, RegularExpression("^(summary|full)$")] string? view)
    {
        var account = UserAccount;
        try { return CreatedResult(view, await service.Run(account, null, input.ScenarioId, HttpContext.RequestAborted)); }
        catch (ApiError e) when (e.Status == 404) { throw new ApiError(400, "scenario_id debe referenciar un escenario accesible y existente."); }
    }

    private IActionResult CreatedResult(string? view, JsonObject result) => CreatedAtAction(nameof(Get), new { id = result["run_id"]!.GetValue<string>() }, view == "summary" ? SimulationService.Summarize(result) : result);

    [Produces("application/json")]
    [HttpGet("api/runs")]
    [EndpointSummary("Consultar el historial de ejecuciones")]
    [EndpointDescription("Puede filtrarse por estado y territorio (city-v1 o pilot-v1). Con include_warnings=1 devuelve un objeto con runs y warnings. Si se omite, devuelve la lista de ejecuciones.")]
    [ProducesResponseType<List<SimulationResponse>>(200)]
    public async Task<IActionResult> List([FromQuery] string? include_warnings, [FromQuery] string? status, [FromQuery] string? territory) =>
        Ok(await service.History(UserAccount, include_warnings == "1", status, territory));

    [Produces("application/json")]
    [HttpGet("api/runs/{id}")]
    [ProducesResponseType<JsonObject>(200)]
    [ProducesResponseType<ErrorResponse>(404, "application/json")]
    [EndpointDescription("Swagger muestra el resumen. Usa view=summary para consultar los indicadores o view=full para descargar todas las matrices. Los clientes de la API que omiten view reciben el resultado completo.")]
    public async Task<IActionResult> Get(string id, [FromQuery] string? view) =>
        Ok(await service.Get(UserAccount, id, view));

    [HttpGet("api/runs/{id}/report.pdf")]
    [EndpointSummary("Descargar el PDF con los tramos viales afectados y el resumen de la ejecución")]
    [ProducesResponseType<FileContentResult>(200, "application/pdf")]
    [ProducesResponseType<ErrorResponse>(404, "application/json")]
    [ProducesResponseType<ErrorResponse>(409, "application/json")]
    public async Task<IActionResult> Report(string id, CancellationToken cancellation) =>
        File(await service.Report(UserAccount, id, cancellation), "application/pdf", $"Pluvia-{id}.pdf");

    [Produces("application/json")]
    [HttpGet("api/runs/contrast-models")]
    [EndpointSummary("Comparar el ML con el simulador usando las mismas entradas")]
    [EndpointDescription("Indicar el run_id del simulador en a y el run_id del ML en b. Devuelve ML menos simulador por celda, en mm. Una pareja incompatible devuelve 409.")]
    [ProducesResponseType<ComparisonResponse>(200)]
    [ProducesResponseType<ErrorResponse>(404, "application/json")]
    [ProducesResponseType<ErrorResponse>(409, "application/json")]
    public async Task<IActionResult> Contrast([FromQuery, Required] string a, [FromQuery, Required] string b, [FromQuery, RegularExpression("^(summary|full)$")] string? view, CancellationToken cancellation) =>
        ComparisonResult(view, await service.Compare(UserAccount, a, b, cancellation, contrastModels: true));

    [Produces("application/json")]
    [HttpGet("api/runs/compare")]
    [EndpointSummary("Comparar las ejecuciones A y B de dos escenarios")]
    [EndpointDescription("Indicar dos run_id del historial. Devuelve A, B y B − A por celda (mm) y la diferencia de superficie que alcanzó 50 mm (ha). Una pareja incompatible devuelve 409.")]
    [ProducesResponseType<ComparisonResponse>(200)]
    [ProducesResponseType<ErrorResponse>(404, "application/json")]
    [ProducesResponseType<ErrorResponse>(409, "application/json")]
    public async Task<IActionResult> Compare([FromQuery, Required] string a, [FromQuery, Required] string b, [FromQuery, RegularExpression("^(summary|full)$")] string? view, CancellationToken cancellation) =>
        ComparisonResult(view, await service.Compare(UserAccount, a, b, cancellation));
    private IActionResult ComparisonResult(string? view, ComparisonResponse data)
    {
        if (view != "summary") return Ok(data);
        static object Metrics(ComparedRun run) => new { run.Run_id, run.Mean_mm, run.Area_ge50_ha, run.Motor, run.Engine_version };
        return Ok(new { A = Metrics(data.A), B = Metrics(data.B), data.Mean_delta_mm, data.Area_ge50_delta_ha,
            data.Report_ha, data.Cell_m, data.Territory_version, data.Index_version, data.Motor, data.Engine_version });
    }
}
