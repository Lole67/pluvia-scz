using Microsoft.AspNetCore.Mvc;

namespace Pluvia.Api.Controllers;

[ApiController]
[Route("api/scenarios")]
[Produces("application/json")]
[ProducesResponseType<ErrorResponse>(401)]
[ProducesResponseType<ErrorResponse>(400)]
public sealed class ScenariosController(SimulationService service) : ControllerBase
{
    private Account UserAccount => AccountsService.Current(HttpContext);

    [HttpGet]
    [ProducesResponseType<List<ScenarioResponse>>(200)]
    public async Task<IActionResult> List(CancellationToken cancellation, [FromQuery] string? territory) => Ok(await service.Scenarios(UserAccount, cancellation, territory));

    [HttpGet("{id}")]
    [ProducesResponseType<ScenarioResponse>(200)]
    [ProducesResponseType<ErrorResponse>(404)]
    public async Task<IActionResult> Get(string id, CancellationToken cancellation) => Ok(await service.GetScenario(UserAccount, id, cancellation));

    [HttpPost]
    [EndpointSummary("Guardar un escenario nuevo o duplicar uno existente")]
    [EndpointDescription("Para duplicar, enviar source_scenario_id con el ID del original, un nombre y los parámetros de la copia. La respuesta conserva el origen y los cambios.")]
    [ProducesResponseType<ErrorResponse>(404)]
    [ProducesResponseType<ScenarioResponse>(201)]
    public async Task<IActionResult> Create(ScenarioRequest input, CancellationToken cancellation)
    {
        var scenario = await service.SaveScenario(UserAccount, input, cancellation: cancellation);
        return CreatedAtAction(nameof(Get), new { id = scenario.Id }, scenario);
    }

    [HttpPut("{id}")]
    [EndpointDescription("Admite repetir la configuración guardada. Si se intenta cambiarla, devuelve 409. Para guardar una variante, usar POST con source_scenario_id.")]
    [ProducesResponseType<ErrorResponse>(409)]
    [ProducesResponseType<IdResponse>(200)]
    [ProducesResponseType<ErrorResponse>(404)]
    public async Task<IActionResult> Update(string id, ScenarioRequest input, CancellationToken cancellation) =>
        Ok(new IdResponse((await service.SaveScenario(UserAccount, input, id, cancellation)).Id));

    [HttpDelete("{id}")]
    [ProducesResponseType(204)]
    [ProducesResponseType<ErrorResponse>(404)]
    [ProducesResponseType<ErrorResponse>(409)]
    public async Task<IActionResult> Delete(string id, CancellationToken cancellation)
    {
        await service.DeleteScenario(UserAccount, id, cancellation);
        return NoContent();
    }

    [HttpGet("{id}/simulations")]
    [ProducesResponseType<List<SimulationResponse>>(200)]
    [ProducesResponseType<ErrorResponse>(404)]
    public async Task<IActionResult> Simulations(string id, CancellationToken cancellation) =>
        Ok(await service.Related(UserAccount, id, cancellation));
}
