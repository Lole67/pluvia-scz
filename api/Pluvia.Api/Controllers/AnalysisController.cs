using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Pluvia.Api.Controllers;

[ApiController]
[Route("api/analysis")]
[Tags("Análisis histórico")]
public sealed class AnalysisController(Database database, Territories areas) : ControllerBase
{
    [HttpGet("zones")]
    [EndpointSummary("Frecuencia de afectación por sector o distrito municipal (districts=true)")]
    public IActionResult Zones(string territory = Territories.City, bool districts = false)
    {
        var account = AccountsService.Current(HttpContext);
        return Ok(areas.GetHistory(territory, districts).Rank(database, account, HttpContext.RequestAborted));
    }

    [HttpGet]
    [EndpointSummary("Frecuencia y acumulación por celda para configuraciones distintas")]
    public IActionResult Get(string territory="city-v1", string motor="simulator", double minRain=0,
        double maxRain=300, int minSamples=3, int? row=null, int? col=null, string? engineVersion=null, bool grid=false)
    {
        var account=AccountsService.Current(HttpContext);
        var manifest=areas.Get(territory).Manifest;
        int rows=(int)manifest["shape"]![0]!, cols=(int)manifest["shape"]![1]!;
        if(motor is not ("simulator" or "ml") || minRain<0 || maxRain>300 || minRain>maxRain || minSamples<1
            || (row==null)!=(col==null) || row is <0 || row>=rows || col is <0 || col>=cols)
            throw new ApiError(400,"Revisa el motor, rango de lluvia, mínimo de muestras y celda.");
        using var db=database.Open();
        using var query=db.CreateCommand();
        query.CommandText="""
            SELECT json_remove(s.parameters,'$.report_polygon','$.prefer_ml','$.territory') AS config,
                   s.id,r.payload, s.created_at FROM simulations s JOIN results r ON r.simulation_id=s.id
            WHERE (s.owner_id=$owner OR $admin=1) AND s.status='completed'
              AND json_extract(r.payload,'$.territory_version')=$version
              AND json_extract(r.payload,'$.index_version')='max-mm-linear-100-v1'
              AND json_extract(r.payload,'$.motor')=$motor
              AND ($engine IS NULL OR json_extract(r.payload,'$.engine_version')=$engine)
              AND json_extract(s.parameters,'$.rain_mm') BETWEEN $low AND $high
            ORDER BY config,s.created_at DESC,s.id
            """;
        query.Parameters.AddWithValue("$owner",account.Id);
        query.Parameters.AddWithValue("$admin",account.Role=="admin"?1:0);
        query.Parameters.AddWithValue("$version",(string)manifest["version"]!);
        query.Parameters.AddWithValue("$motor",motor);
        query.Parameters.AddWithValue("$engine",(object?)engineVersion ?? DBNull.Value);
        query.Parameters.AddWithValue("$low",minRain);
        query.Parameters.AddWithValue("$high",maxRain);
        var count=new int[rows*cols]; var hits=new int[count.Length]; var sum=new double[count.Length];
        var indexSum=new double[count.Length]; var visited=new bool[count.Length];
        var newest = new string?[count.Length]; var latestHit = new bool[count.Length];
        var versions = new SortedSet<string>();
        var evidence=new List<object>(); string? previous=null;
        int configs=0,runs=0,skipped=0;
        using var reader=query.ExecuteReader();
        while(reader.Read())
        {
            HttpContext.RequestAborted.ThrowIfCancellationRequested();
            using var doc=JsonDocument.Parse(reader.GetString(2));
            if(!doc.RootElement.TryGetProperty("maximum_mm",out var peak) ||
               !doc.RootElement.TryGetProperty("report_weights",out var weights) ||
               !IsGrid(peak,rows,cols) || !IsGrid(weights,rows,cols)) { skipped++; continue; }
            var config=reader.GetString(0);
            if(config!=previous){ Array.Clear(visited); configs++; previous=config; }
            runs++;
            versions.Add(doc.RootElement.GetProperty("engine_version").GetString()!);
            var timestamp=reader.GetString(3);
            int r=0;
            var weightRows=weights.EnumerateArray();
            foreach(var peakRow in peak.EnumerateArray())
            {
                weightRows.MoveNext();
                var values=peakRow.EnumerateArray(); int c=0;
                foreach(var w in weightRows.Current.EnumerateArray())
                {
                    values.MoveNext(); int i=r*cols+c;
                    if(!visited[i] && w.GetDouble()>0)
                    {
                        visited[i]=true; var value=values.Current.GetDouble();
                        count[i]++; sum[i]+=value; indexSum[i]+=Math.Clamp(value,0,100);
                        if(value>=50) hits[i]++;
                        if(string.CompareOrdinal(timestamp,newest[i])>0){ newest[i]=timestamp; latestHit[i]=value>=50; }
                        if(row==r && col==c) evidence.Add(new {run_id=reader.GetString(1),maximum_mm=value});
                    }
                    c++;
                }
                r++;
            }
        }
        if(row.HasValue) return Ok(new {row,col,scenarios=evidence});
        var mean=new double?[count.Length]; var index=new double?[count.Length];
        for(int i=0;i<count.Length;i++)
            if(count[i]>0){mean[i]=Math.Round(sum[i]/count[i],2);index[i]=Math.Round(indexSum[i]/count[i],2);}
        var firstCrossings = Enumerable.Range(0,count.Length)
            .Where(i=>count[i]>=Math.Max(2,minSamples) && hits[i]==1 && latestHit[i]).ToArray();
        if(!grid) return Ok(new {territory,motor,versions,configs,runs,skipped,
            supported_cells=count.Count(n=>n>=minSamples), first_crossings=firstCrossings.Length,min_samples=minSamples});
        return Ok(new {rows,cols,territory,motor,versions,origin=manifest["origin_west_north"],cell_m=manifest["cell_m"],crs=manifest["crs"],configs,runs,skipped,count,hits,mean_mm=mean,mean_index=index,min_samples=minSamples,first_crossings=firstCrossings});
    }
    private static bool IsGrid(JsonElement grid,int rows,int cols) =>
        grid.ValueKind==JsonValueKind.Array && grid.GetArrayLength()==rows &&
        grid.EnumerateArray().All(r=>r.ValueKind==JsonValueKind.Array && r.GetArrayLength()==cols);
}
