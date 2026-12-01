using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Pluvia.Api;

public sealed class HistoryOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        // Prepopulate Try it out without intercepting the UI's own OpenAPI request.
        if (operation.Parameters?.FirstOrDefault(p => p.Name == "view") is OpenApiParameter view)
            view.Example = System.Text.Json.Nodes.JsonValue.Create("summary");
        if (context.ApiDescription.HttpMethod != "GET" || context.ApiDescription.RelativePath != "api/runs") return;
        var history = context.SchemaGenerator.GenerateSchema(typeof(HistoryResponse), context.SchemaRepository);
        var content = operation.Responses!["200"].Content!["application/json"];
        content.Schema = new OpenApiSchema { OneOf = [content.Schema!, history] };
    }
}
