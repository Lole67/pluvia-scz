using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace Pluvia.Api;

public sealed class Territories
{
    public const string Pilot = "pilot-v1";
    public const string City = "city-v1";
    private readonly Dictionary<string, Lazy<TerritoryResponse>> areas;

    private readonly Dictionary<string, Lazy<ZoneHistory>> histories;

    public Territories(string root)
    {
        areas = new[] { Pilot, City }.ToDictionary(id => id, id => new Lazy<TerritoryResponse>(() => Read(root, id)));
        histories = (from id in areas.Keys from kind in new[] { "zone", "district" } select (id, kind))
            .ToDictionary(key => key.id + "/" + key.kind, key => new Lazy<ZoneHistory>(() =>
            JsonSerializer.Deserialize<ZoneHistory>(File.ReadAllText(Path.Combine(root, "data", key.id, key.kind + "-history.json")), JsonDefaults.Options)!));
    }

    public ZoneHistory GetHistory(string id, bool districts = false) => histories.TryGetValue(id + (districts ? "/district" : "/zone"), out var history)
        ? history.Value : throw new ApiError(400, "Cobertura territorial desconocida.");

    public TerritoryResponse Get(string? id)
    {
        if (!areas.TryGetValue(id ?? Pilot, out var area)) throw new ApiError(400, "Cobertura territorial desconocida.");
        return area.Value;
    }

    private static TerritoryResponse Read(string root, string id)
    {
        var directory = Path.Combine(root, "data", id);
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "manifest.json")))!.AsObject();
        using var file = File.OpenRead(Path.Combine(directory, id == City ? "cells.geojson.gz" : "cells.geojson"));
        using var gzip = id == City ? new GZipStream(file, CompressionMode.Decompress, true) : null;
        var geo = JsonNode.Parse((Stream?)gzip ?? file)!.AsObject();
        var soilFile = Path.Combine(directory, "soilgrids.json");
        var soil = File.Exists(soilFile) ? JsonNode.Parse(File.ReadAllText(soilFile))!.AsObject() : null;
        bool leaflet = new[] { "leaflet.js", "leaflet.css" }.All(name => File.Exists(Path.Combine(root, "flood/static/vendor/leaflet", name)));
        return new(manifest, geo, leaflet, JsonNode.DeepEquals(soil?["territory_version"], manifest["version"]) ? soil : null);
    }
}
