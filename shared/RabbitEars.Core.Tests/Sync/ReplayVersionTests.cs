using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using RabbitEars.Core.Session;
using RabbitEars.Core.Sync;
using YamlDotNet.Serialization;

namespace RabbitEars.Core.Tests.Sync;

/// <summary>
/// ActionQueue.ReplayVersion stays the oldest server release that replays what this build queues:
/// the requests of the operations it queues, as openapi.yaml describes them, hash to
/// ActionQueue.ReplayFingerprint, less the parts ActionQueue.GatedParts names: each is recorded only for
/// a server that lists its feature, so a batch claiming the replay version never holds one for an older server.
/// </summary>
public class ReplayVersionTests
{
    private static Dictionary<object, object> Spec() =>
        new DeserializerBuilder().Build().Deserialize<Dictionary<object, object>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Repository", "openapi.yaml")));

    private static string Version(Dictionary<object, object> spec) => (string)((Dictionary<object, object>)spec["info"])["version"];

    [Fact]
    public void TheQueuedRequestsAreTheReplayVersions()
    {
        var spec = Spec();
        var fingerprint = ReplayFingerprint.Of(spec, ActionQueue.Operations.Keys, ActionQueue.GatedParts);
        Assert.True(ActionQueue.ReplayFingerprint == fingerprint,
            $"A request this build queues differs from the one fingerprinted, or the queue sends another operation "
            + $"({string.Join(", ", ActionQueue.Operations.Keys)}): set ActionQueue.ReplayVersion to openapi.yaml's version, "
            + $"{Version(spec)}, and ReplayFingerprint to {fingerprint}.");
    }

    [Fact]
    public void TheReplayVersionIsNoLaterThanTheSpecs() =>
        Assert.False(VersionMismatch.Precedes(Version(Spec()), ActionQueue.ReplayVersion));

    [Fact]
    public void EveryOperationTheQueueSendsIsReplayableAtItsMethodAndPath()
    {
        var paths = (Dictionary<object, object>)Spec()["paths"];
        foreach (var (id, (method, path)) in ActionQueue.Operations)
        {
            var found = paths.SelectMany(p => ((Dictionary<object, object>)p.Value)
                    .Where(o => o.Value is Dictionary<object, object> operation && Equals(operation.GetValueOrDefault("operationId"), id))
                    .Select(o => (Method: ((string)o.Key).ToUpperInvariant(), Path: (string)p.Key, Operation: (Dictionary<object, object>)o.Value)))
                .ToList();
            var operation = Assert.Single(found);
            Assert.Equal((method, path), (operation.Method, operation.Path));
            Assert.Equal("true", operation.Operation.GetValueOrDefault("x-replayable"));
        }
    }

    [Fact]
    public void EveryGatedPartIsInTheSpecAndIsWhatTheFingerprintLeavesOut()
    {
        var spec = Spec();
        var all = ActionQueue.GatedParts;
        var fingerprint = ReplayFingerprint.Of(spec, ActionQueue.Operations.Keys, all);
        foreach (var part in all)
            Assert.NotEqual(fingerprint, ReplayFingerprint.Of(spec, ActionQueue.Operations.Keys, [.. all.Where(g => g != part)]));
    }

    [Fact]
    public void EveryGatedPartNamesAFeatureTheSpecSaysTheServerLists()
    {
        var text = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Repository", "openapi.yaml")), @"\s+", " ");
        foreach (var gated in ActionQueue.GatedParts)
            Assert.Contains($"lists {gated.Feature}", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFingerprintLeavesOutGatedPartsAndSeesEveryOtherParameterChange()
    {
        var operations = ActionQueue.Operations.Keys;
        var fingerprint = ReplayFingerprint.Of(Spec(), operations, ActionQueue.GatedParts);
        string Changed(string operationId, Action<List<object>> change)
        {
            var spec = Spec();
            var operation = ReplayFingerprint.Operation(spec, operationId);
            change((List<object>)operation["parameters"]);
            return ReplayFingerprint.Of(spec, operations, ActionQueue.GatedParts);
        }
        static void Drop(List<object> parameters, string name) =>
            parameters.RemoveAll(x => x is Dictionary<object, object> d && (d.GetValueOrDefault("name") as string == name || d.GetValueOrDefault("$ref") as string == name));

        // Dropping a parameter the gate names changes nothing; an ungated one does.
        Assert.Equal(fingerprint, Changed("dismissWatchState", p => p.Add(new Dictionary<object, object> { ["name"] = "endRuns", ["in"] = "query", ["schema"] = new Dictionary<object, object> { ["type"] = "string" } })));
        Assert.NotEqual(fingerprint, Changed("dismissWatchState", p => Drop(p, "at")));
        Assert.NotEqual(fingerprint, Changed("dismissWatchState", p => p.Add(new Dictionary<object, object> { ["name"] = "force", ["in"] = "query", ["schema"] = new Dictionary<object, object> { ["type"] = "boolean" } })));
        Assert.NotEqual(fingerprint, Changed("deletePlaylistProgress", p => Drop(p, "#/components/parameters/ProgressAt")));
    }

    [Fact]
    public void TheFingerprintSeesARequestBodyChangeAndNoProseChange()
    {
        var operations = ActionQueue.Operations.Keys;
        var fingerprint = ReplayFingerprint.Of(Spec(), operations, ActionQueue.GatedParts);
        string Changed(Action<Dictionary<object, object>> change)
        {
            var spec = Spec();
            var schemas = (Dictionary<object, object>)((Dictionary<object, object>)spec["components"])["schemas"];
            change((Dictionary<object, object>)((Dictionary<object, object>)schemas["WatchStateInput"])["properties"]);
            return ReplayFingerprint.Of(spec, operations, ActionQueue.GatedParts);
        }

        Assert.Equal(fingerprint, Changed(p => ((Dictionary<object, object>)p["positionMs"])["description"] = "Reworded."));
        Assert.NotEqual(fingerprint, Changed(p => ((Dictionary<object, object>)p["positionMs"])["minimum"] = "1"));
        Assert.NotEqual(fingerprint, Changed(p =>
        {
            p["positionMillis"] = p["positionMs"];
            p.Remove("positionMs");
        }));
    }
}

/// <summary>
/// A SHA-256 over each queued operation's method, path, parameters, request body and
/// x-replayable, every $ref resolved, with object keys sorted and prose (description, summary,
/// example, examples) left out.
/// </summary>
internal static class ReplayFingerprint
{
    private static readonly HashSet<string> Prose = ["description", "summary", "example", "examples"];
    private static readonly HashSet<string> Methods = ["get", "put", "post", "delete", "patch"];

    /// <summary>The operation operationId names, as the spec's map of it.</summary>
    public static Dictionary<object, object> Operation(Dictionary<object, object> spec, string operationId) =>
        ((Dictionary<object, object>)spec["paths"]).Values.Cast<Dictionary<object, object>>()
            .SelectMany(item => item.Values.OfType<Dictionary<object, object>>())
            .Single(o => Equals(o.GetValueOrDefault("operationId"), operationId));

    /// <summary>The hash of operations' requests, less each of gated: a named parameter or body property, or a whole operation.</summary>
    public static string Of(Dictionary<object, object> spec, IEnumerable<string> operations, IReadOnlyList<ActionQueue.GatedPart> gated)
    {
        var whole = gated.Where(g => g.Parameter is null && g.BodyProperty is null).Select(g => g.Operation).ToHashSet();
        operations = operations.Where(o => !whole.Contains(o)).ToList();
        var left = gated.Where(g => g.Parameter is not null || g.BodyProperty is not null).ToList();
        var found = new SortedDictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var (path, item) in (Dictionary<object, object>)spec["paths"])
        {
            var methods = (Dictionary<object, object>)item;
            foreach (var (method, value) in methods)
            {
                if (!Methods.Contains((string)method) || value is not Dictionary<object, object> operation) continue;
                if (operation.GetValueOrDefault("operationId") is not string id || !operations.Contains(id)) continue;
                var request = Sorted(new()
                {
                    ["method"] = JsonValue.Create((string)method),
                    ["path"] = JsonValue.Create((string)path),
                    ["pathParameters"] = Resolve(spec, methods.GetValueOrDefault("parameters"), []),
                    ["parameters"] = Resolve(spec, operation.GetValueOrDefault("parameters"), []),
                    ["requestBody"] = Resolve(spec, operation.GetValueOrDefault("requestBody"), []),
                    ["x-replayable"] = Resolve(spec, operation.GetValueOrDefault("x-replayable"), []),
                });
                foreach (var part in left.Where(g => g.Operation == id))
                {
                    if (part.Parameter is { } name && request["parameters"] is JsonArray parameters)
                        foreach (var named in parameters.Where(x => x?["name"]?.ToString() == name).ToList()) parameters.Remove(named);
                    else if (request["requestBody"]?["content"]?["application/json"]?["schema"]?["properties"] is JsonObject properties)
                        properties.Remove(part.BodyProperty!);
                }
                found[id] = request;
            }
        }
        Assert.Empty(operations.Except(found.Keys));
        var canonical = new JsonObject(found).ToJsonString();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    /// <summary>node as JSON. named says its keys are names, a properties map's, kept though one is a prose keyword. A $ref met again inside itself stays a $ref.</summary>
    private static JsonNode? Resolve(Dictionary<object, object> spec, object? node, HashSet<string> open, bool named = false)
    {
        switch (node)
        {
            case null:
                return null;
            case Dictionary<object, object> map:
                var reference = map.GetValueOrDefault("$ref") as string;
                var rest = map.Where(p => (string)p.Key != "$ref" && (named || !Prose.Contains((string)p.Key)))
                    .ToDictionary(p => (string)p.Key, p => Resolve(spec, p.Value, open, !named && (string)p.Key == "properties"));
                if (reference is null) return Sorted(rest);
                if (open.Contains(reference))
                {
                    rest["$ref"] = JsonValue.Create(reference);
                    return Sorted(rest);
                }
                var target = Resolve(spec, Lookup(spec, reference), [.. open, reference]);
                if (rest.Count == 0) return target;
                rest["$ref"] = target;
                return Sorted(rest);
            case List<object> list:
                return new JsonArray([.. list.Select(item => Resolve(spec, item, open))]);
            default:
                return JsonValue.Create(node.ToString());
        }
    }

    private static JsonObject Sorted(Dictionary<string, JsonNode?> map) =>
        new(map.OrderBy(p => p.Key, StringComparer.Ordinal));

    private static object Lookup(Dictionary<object, object> spec, string reference)
    {
        Assert.StartsWith("#/", reference);
        object node = spec;
        foreach (var part in reference[2..].Split('/'))
            node = ((Dictionary<object, object>)node)[part.Replace("~1", "/").Replace("~0", "~")];
        return node;
    }
}
