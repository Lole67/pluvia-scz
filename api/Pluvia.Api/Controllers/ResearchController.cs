using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;

namespace Pluvia.Api.Controllers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record FieldObservation(string Observed_at, string Source, string Origin, double? Confidence,
    int? Row, int? Col, string Note, double? Maximum_mm, ScenarioInput? Event);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record ObservationBatch(string Territory, List<FieldObservation> Observations);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record TrainingRequest(string Territory, [Range(0,int.MaxValue)] int Seed, string? Batch_id);

[ApiController]
[Route("api/admin/research")]
[Tags("Observaciones y entrenamiento")]
public sealed class ResearchController(Database database, Territories areas, PythonEngine engine) : ControllerBase
{
    private string Folder(string territory)
    {
        if (territory is not (Territories.City or Territories.Pilot)) throw new ApiError(400,"Territorio desconocido.");
        var path = Path.Combine(Path.GetDirectoryName(database.PathName)!, "research", territory);
        Directory.CreateDirectory(path);
        return path;
    }
    private static string Digest(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();
    private static bool ValidId(string? id) => id?.Length == 64 && id.All(char.IsAsciiHexDigit);
    private static void Publish(string path, string content)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            System.IO.File.WriteAllText(tmp,content);
            try { System.IO.File.Move(tmp,path); }
            catch (IOException) when (System.IO.File.Exists(path)) { }
        }
        finally { System.IO.File.Delete(tmp); }
    }
    [HttpPost("observations")]
    [EndpointSummary("Importar un lote externo y validar todas sus observaciones")]
    [RequestSizeLimit(1024*1024)]
    public IActionResult Import(ObservationBatch batch)
    {
        AccountsService.Current(HttpContext,true);
        var folder = Folder(batch.Territory);
        var manifest = areas.Get(batch.Territory).Manifest;
        int rows = (int)manifest["shape"]![0]!, cols = (int)manifest["shape"]![1]!;
        if (batch.Observations is null || batch.Observations.Count is <1 or >500) throw new ApiError(400,"Envía entre 1 y 500 observaciones.");
        var unique = new HashSet<string>();
        foreach (var o in batch.Observations)
        {
            if (o is null || !DateTimeOffset.TryParseExact(o.Observed_at, new[]{"yyyy-MM-dd'T'HH:mm:ssK","yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"}, CultureInfo.InvariantCulture, DateTimeStyles.None,out var date)
                || !System.Text.RegularExpressions.Regex.IsMatch(o.Observed_at,@"(Z|[+-]\d{2}:\d{2})$") || date>DateTimeOffset.UtcNow
                || string.IsNullOrWhiteSpace(o.Source) || string.IsNullOrWhiteSpace(o.Note) || o.Origin is not ("campo" or "instrumento" or "registro")
                || o.Confidence is null or <0 or >1 || o.Row is null or <0 || o.Row>=rows || o.Col is null or <0 || o.Col>=cols
                || o.Maximum_mm is <0 || (o.Event is null)!=(o.Maximum_mm is null))
                throw new ApiError(400,"Revisa fecha con zona, fuente, origen, confianza, celda y etiqueta de máximo observado.");
            if (o.Event is not null)
            {
                o.Event.Validate(manifest);
                if (o.Event.Territory!=batch.Territory || o.Event.Drain_polygon!=null || o.Event.Prefer_ml==true)
                    throw new ApiError(400,"El evento observado requiere el mismo territorio y entradas compatibles.");
            }
            if (!unique.Add(JsonDefaults.Encode(o))) throw new ApiError(400,"Observación duplicada en el lote.");
        }
        var content=JsonDefaults.Encode(batch);
        var id=Digest(content);
        Publish(Path.Combine(folder,id+".json"),content);
        return Ok(new {batch_id=id, count=batch.Observations.Count});
    }
    [HttpGet]
    [EndpointSummary("Consultar lotes, versiones evaluadas y versión activa del territorio")]
    public IActionResult List(string territory)
    {
        AccountsService.Current(HttpContext,true);
        var folder=Folder(territory);
        var batches=Directory.GetFiles(folder,"*.json").Where(f=>ValidId(Path.GetFileNameWithoutExtension(f))).Select(f=>Path.GetFileNameWithoutExtension(f)).Order().ToArray();
        var versions=Directory.GetDirectories(folder,"v-*").Where(d=>System.IO.File.Exists(Path.Combine(d,"receipt.json")))
            .Select(d=>JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(d,"receipt.json")))).ToArray();
        var active=Path.Combine(folder,"active.txt");
        return Ok(new {batches,versions,active_version=System.IO.File.Exists(active)?System.IO.File.ReadAllText(active):"incluida"});
    }
    [HttpGet("observations/{id}")]
    [EndpointSummary("Recuperar el archivo de evidencia por identificador")]
    public IActionResult ReadBatch(string territory,string id)
    {
        AccountsService.Current(HttpContext,true);
        var folder=Folder(territory);
        if(!ValidId(id) || !System.IO.File.Exists(Path.Combine(folder,id+".json"))) throw new ApiError(404,"Lote desconocido.");
        return Ok(JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(folder,id+".json"))));
    }
    [HttpPost("versions/{version}/activate")]
    [EndpointSummary("Activar una versión que superó la evaluación")]
    public IActionResult Activate(string territory,string version)
    {
        AccountsService.Current(HttpContext,true);
        var folder=Folder(territory);
        if(!version.StartsWith("v-") || !ValidId(version[2..])) throw new ApiError(400,"Versión inválida.");
        var receipt=Path.Combine(folder,version,"receipt.json");
        if(!System.IO.File.Exists(receipt)) throw new ApiError(404,"Versión desconocida.");
        if((bool?)JsonNode.Parse(System.IO.File.ReadAllText(receipt))?["eligible"]!=true)
            throw new ApiError(409,"El modelo no superó los criterios de validación.");
        var temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
        System.IO.File.WriteAllText(temp,version);
        System.IO.File.Move(temp,Path.Combine(folder,"active.txt"),true);
        return Ok(new {active_version=version});
    }
    [HttpPost("train")]
    [EndpointSummary("Crear un conjunto de datos versionado y evaluar un modelo manualmente")]
    public async Task<IActionResult> Train(TrainingRequest input, CancellationToken cancellation)
    {
        var admin=AccountsService.Current(HttpContext,true);
        var folder=Folder(input.Territory);
        string? batch=null;
        if(input.Batch_id!=null)
        {
            if(!ValidId(input.Batch_id)) throw new ApiError(400,"Identificador de lote inválido.");
            batch=Path.Combine(folder,input.Batch_id+".json");
            if(!System.IO.File.Exists(batch)) throw new ApiError(404,"Lote desconocido.");
        }
        var result = await engine.Call(new {operation="train",territory=input.Territory,seed=input.Seed,folder,batch,admin=admin.Id},cancellation,TimeSpan.FromMinutes(15));
        if(result["training_error"] is { } reason) throw new ApiError(422,reason.GetValue<string>());
        return Ok(result);
    }
}
