using System.Text.Json;
using MeOwVERsE.KittenKitten.Common.Domain;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace MeOwVERsE.Mcp.Presentation;

internal static class ToolErrorFilter
{
    // Binding happens before ConsultTools.Invoke. Validate against the advertised schema
    // so missing/mistyped arguments also use the shared contract.
    internal static async ValueTask<CallToolResult> Invoke(RequestContext<CallToolRequestParams> context,
        McpRequestHandler<CallToolRequestParams, CallToolResult> next, CancellationToken cancellationToken)
    {
        try
        {
            if (context.MatchedPrimitive is McpServerTool tool)
            {
                var schema = tool.ProtocolTool.InputSchema;
                var arguments = context.Params?.Arguments;
                if (schema.TryGetProperty("required", out var required))
                    foreach (var name in required.EnumerateArray().Select(p => p.GetString()!))
                        if (arguments is null || !arguments.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null)
                            throw new ArgumentException($"Missing required argument: {name}");
                if (arguments is not null && schema.TryGetProperty("properties", out var properties))
                    foreach (var (name, value) in arguments)
                    {
                        if (!properties.TryGetProperty(name, out var property) || !property.TryGetProperty("type", out var type)) continue;
                        var types = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()).ToArray() : [type.GetString()];
                        var actual = value.ValueKind switch
                        {
                            JsonValueKind.String => "string", JsonValueKind.Null => "null",
                            JsonValueKind.Number => "number", JsonValueKind.True or JsonValueKind.False => "boolean",
                            JsonValueKind.Array => "array", _ => "object"
                        };
                        var integer = actual == "number" && types.Contains("integer") && value.TryGetInt64(out _);
                        if (!types.Contains(actual) && !integer) throw new ArgumentException($"Invalid argument type: {name}");
                        if (actual == "string" && property.TryGetProperty("format", out var format) && format.GetString() == "uuid" && !Guid.TryParse(value.GetString(), out _))
                            throw new ArgumentException($"Invalid UUID argument: {name}");
                    }
            }
            return await next(context, cancellationToken);
        }
        catch (McpProtocolException) { throw; }
        catch (McpException ex)
        {
            // ConsultTools already mapped this failure; request filters must return
            // error content explicitly because the SDK redacts filter exceptions.
            try
            {
                var error = JsonSerializer.Deserialize<AdapterError>(ex.Message);
                if (error is { Code: not null, Message: not null } && Enum.IsDefined(error.Kind))
                    return new() { IsError = true, Content = [new TextContentBlock { Text = JsonSerializer.Serialize(error) }] };
            }
            catch (JsonException) { }
            return new() { IsError = true, Content = [new TextContentBlock
                { Text = JsonSerializer.Serialize(ErrorMapper.FromException(new ArgumentException("Invalid tool arguments."))) }] };
        }
        catch (Exception ex)
        {
            return new() { IsError = true, Content = [new TextContentBlock { Text = JsonSerializer.Serialize(ErrorMapper.FromException(ex)) }] };
        }
    }
}
