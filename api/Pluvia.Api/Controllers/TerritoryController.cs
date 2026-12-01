using Microsoft.AspNetCore.Mvc;

namespace Pluvia.Api.Controllers;

[ApiController]
[Route("api/territory")]
[Tags("Territorio")]
public sealed class TerritoryController(Territories territories) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("Consultar la cobertura territorial y su malla")]
    [EndpointDescription("Usar id=city-v1 para Santa Cruz y río Piraí, o id=pilot-v1 para el piloto histórico. Al omitir id se devuelve el piloto.")]
    [Produces("application/json")]
    [ProducesResponseType<ErrorResponse>(400)]
    [ProducesResponseType<TerritoryResponse>(200)]
    [ProducesResponseType<ErrorResponse>(401)]
    public IActionResult Get([FromQuery] string? id = null) { AccountsService.Current(HttpContext); return Ok(territories.Get(id)); }
}
