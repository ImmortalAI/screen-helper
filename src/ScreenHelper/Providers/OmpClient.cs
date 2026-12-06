using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenHelper.Providers;

internal sealed class OmpClient(Settings settings) : IScreenshotProvider
{
    // OMP's @file loader skips an oversized PNG before attempting to resize it.
    private const int MaxImageBytes = 25 * 1024 * 1024;
    private const string ModelRequests =
        "{\"id\":\"protocol\",\"type\":\"negotiate_protocol\",\"protocolVersion\":2}\n" +
        "{\"id\":\"model\",\"type\":\"get_state\"}\n" +
        "{\"id\":\"available\",\"type\":\"get_available_models\"}\n";
    private const string NoModelSwitching = """
        retry:
          modelFallback: false
        contextPromotion:
          enabled: false
        """;

    private readonly CliProxy _proxy = new(settings.OmpProxy, omp: true);

    public string Name => "OMP";

    public async Task<ProviderResult> AskAsync(string screenshotPath, string prompt)
    {
        int seconds = CliProcess.EffectiveTimeout(settings.TimeoutSeconds);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var token = deadline.Token;
        if (new FileInfo(screenshotPath).Length > MaxImageBytes)
            return new(false, "OMP принимает снимки размером не более 25 МиБ. Снимок не отправлен.");

        string workingDirectory = Path.GetDirectoryName(screenshotPath)!;
        string? configPath = null;
        try
        {
            var policy = await ReadSettingAsync("images.blockImages", workingDirectory, token,
                static value => value.ValueKind switch
                {
                    JsonValueKind.False => new(true, string.Empty),
                    JsonValueKind.True => new(false, "В OMP отключена передача изображений (images.blockImages). Снимок не отправлен."),
                    _ => null
                }).ConfigureAwait(false);
            if (!policy.Success)
                return policy;

            var selector = settings.OmpModel?.Trim();
            if (string.IsNullOrEmpty(selector))
            {
                var role = await ReadSettingAsync("modelRoles", workingDirectory, token, static roles =>
                {
                    if (roles.ValueKind != JsonValueKind.Object)
                        return null;
                    return new(true, string.IsNullOrWhiteSpace(Text(roles, "default")) ? string.Empty : "@default");
                }).ConfigureAwait(false);
                if (!role.Success)
                    return role;
                selector = role.Text;
            }

            configPath = Path.Combine(workingDirectory, $".omp-{Guid.NewGuid():N}.yml");
            await File.WriteAllTextAsync(configPath, NoModelSwitching, token).ConfigureAwait(false);

            // An explicit @default lets OMP resolve the configured role, but forbids
            // silently replacing an unavailable role with an unrelated provider default.
            var probe = HeadlessStartInfo(workingDirectory, configPath);
            probe.ArgumentList.Add("--mode");
            probe.ArgumentList.Add("rpc");
            probe.ArgumentList.Add("--no-ui");
            if (selector.Length != 0)
                AddModel(probe, selector);

            var state = await RunAsync(probe, ModelRequests, token).ConfigureAwait(false);
            if (!state.Success)
                return state;
            var selection = ReadModel(state, probe, out string? thinkingLevel);
            if (!selection.Success)
                return selection;

            var info = HeadlessStartInfo(workingDirectory, configPath);
            info.ArgumentList.Add("-p");
            AddModel(info, selection.Text);
            if (thinkingLevel != null)
            {
                info.ArgumentList.Add("--thinking");
                info.ArgumentList.Add(thinkingLevel);
            }
            info.ArgumentList.Add("@" + Path.GetFileName(screenshotPath));
            return await RunAsync(info, prompt, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return new(false, CliProcess.TimeoutMessage(Name, seconds));
        }
        finally
        {
            if (configPath != null)
                File.Delete(configPath);
        }
    }

    private async Task<ProviderResult> ReadSettingAsync(string key, string workingDirectory,
        CancellationToken token, Func<JsonElement, ProviderResult?> parse)
    {
        var info = _proxy.CreateStartInfo(settings.OmpExecutable, workingDirectory);
        info.ArgumentList.Add("config");
        info.ArgumentList.Add("get");
        info.ArgumentList.Add(key);
        info.ArgumentList.Add("--json");
        var result = await RunAsync(info, string.Empty, token).ConfigureAwait(false);
        if (!result.Success)
            return result;

        try
        {
            using var json = JsonDocument.Parse(result.Text);
            return parse(Property(json.RootElement, "value"))
                ?? MetadataError($"OMP не сообщил настройку {key}.", result);
        }
        catch (JsonException)
        {
            return MetadataError($"Не удалось прочитать настройку OMP {key}.", result);
        }
    }

    private ProcessStartInfo HeadlessStartInfo(string workingDirectory, string configPath)
    {
        var info = _proxy.CreateStartInfo(settings.OmpExecutable, workingDirectory);
        info.ArgumentList.Add("--no-tools");
        info.ArgumentList.Add("--no-session");
        info.ArgumentList.Add("--no-prewalk");
        info.ArgumentList.Add("--config");
        info.ArgumentList.Add(configPath);
        return info;
    }

    private Task<ProviderResult> RunAsync(ProcessStartInfo info, string prompt, CancellationToken token) =>
        CliProcess.RunAsync(info, Name, prompt, settings.TimeoutSeconds, token, _proxy);

    private static void AddModel(ProcessStartInfo info, string selector)
    {
        info.ArgumentList.Add("--model");
        info.ArgumentList.Add(selector);
    }

    private ProviderResult ReadModel(ProviderResult state, ProcessStartInfo info, out string? thinkingLevel)
    {
        thinkingLevel = null;
        try
        {
            using var modelResponse = FindResponse(state.Text, "model");
            if (modelResponse == null)
                return MetadataError("OMP не вернул сведения о выбранной модели.", state);
            var frame = modelResponse.RootElement;
            if (Property(frame, "success").ValueKind != JsonValueKind.True)
                return MetadataError(RpcError(frame, info) ?? "OMP не смог определить модель.", state);

            var data = Property(frame, "data");
            var model = Property(data, "model");
            var provider = Text(model, "provider");
            var id = Text(model, "id");
            if (string.IsNullOrEmpty(provider) || string.IsNullOrEmpty(id))
                return MetadataError("В OMP нет доступной модели. Проверьте OmpModel и авторизацию через omp login.", state);

            var upstream = UpstreamPin(model);
            string selector = upstream == null ? $"{provider}/{id}" : $"{provider}/{id}@{upstream}";
            if (!SendsImages(model))
                return MetadataError($"Модель OMP '{_proxy.Redact(selector, info)}' или её маршрут не принимает изображения. Укажите другую модель в OmpModel.", state);

            // An exact --model may resolve even without credentials. RPC lists only
            // available models, respecting authorization and enabledModels.
            using var availableResponse = FindResponse(state.Text, "available");
            var available = availableResponse?.RootElement ?? default;
            var models = Property(Property(available, "data"), "models");
            if (Property(available, "success").ValueKind != JsonValueKind.True || models.ValueKind != JsonValueKind.Array)
                return MetadataError(RpcError(available, info) ?? "OMP не вернул список доступных моделей.", state);
            if (!IsAvailable(models, provider, id, upstream))
                return MetadataError($"Модель OMP '{_proxy.Redact(selector, info)}' недоступна. Проверьте enabledModels и авторизацию через omp login.", state);

            thinkingLevel = Text(data, "configuredThinkingLevel");
            return new(true, selector);
        }
        catch (JsonException)
        {
            return MetadataError("Не удалось прочитать сведения о выбранной модели OMP.", state);
        }
    }

    private string? RpcError(JsonElement frame, ProcessStartInfo info) =>
        Text(frame, "error") is { } error ? _proxy.Redact(error, info) : null;

    private static JsonDocument? FindResponse(string ndjson, string id)
    {
        using var lines = new StringReader(ndjson);
        while (lines.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            var json = JsonDocument.Parse(line);
            if (Text(json.RootElement, "type") == "rpc_chunk")
            {
                using var first = json;
                json = ReassembleFrame(first.RootElement, lines);
            }
            if (Text(json.RootElement, "type") == "response" && Text(json.RootElement, "id") == id)
                return json;
            json.Dispose();
        }
        return null;
    }

    // RPC v2 sends a consecutive run of base64 chunks for a response over 1 MiB.
    // Decode directly into the response buffer, bounded by OMP's reassembly limit.
    private static JsonDocument ReassembleFrame(JsonElement first, StringReader lines)
    {
        const int maxFrameBytes = 64 * 1024 * 1024;
        var id = Text(first, "chunkId");
        int size = Integer(first, "byteLength");
        int count = Integer(first, "count");
        if (string.IsNullOrEmpty(id) || size <= 0 || size > maxFrameBytes || count < 2 || count > size)
            throw new JsonException("Invalid OMP RPC chunk header.");

        var bytes = GC.AllocateUninitializedArray<byte>(size);
        int offset = 0;
        for (int index = 0; index < count; index++)
        {
            using var next = index == 0 ? null
                : JsonDocument.Parse(lines.ReadLine() ?? throw new JsonException("Incomplete OMP RPC frame."));
            var chunk = next?.RootElement ?? first;
            var data = Text(chunk, "data");
            if (Text(chunk, "type") != "rpc_chunk" || Text(chunk, "chunkId") != id ||
                Integer(chunk, "index") != index || Integer(chunk, "count") != count ||
                Integer(chunk, "byteLength") != size || string.IsNullOrEmpty(data) ||
                !Convert.TryFromBase64String(data, bytes.AsSpan(offset), out int written) || written == 0)
                throw new JsonException("Invalid OMP RPC chunk.");
            offset += written;
        }
        if (offset != size)
            throw new JsonException("Incorrect OMP RPC frame length.");
        return JsonDocument.Parse(bytes.AsMemory());
    }

    private static bool IsAvailable(JsonElement models, string provider, string id, string? upstream)
    {
        foreach (var model in models.EnumerateArray())
        {
            if (!TextEquals(model, "id", id) || !TextEquals(model, "provider", provider))
                continue;
            // An unpinned catalog entry permits any upstream. A pinned entry does not.
            var allowedUpstream = UpstreamPin(model);
            if (allowedUpstream == null || allowedUpstream == upstream)
                return true;
        }
        return false;
    }

    private static bool SendsImages(JsonElement model)
    {
        var input = Property(model, "input");
        if (input.ValueKind != JsonValueKind.Array)
            return false;
        foreach (var item in input.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || !item.ValueEquals("image"))
                continue;

            var api = Text(model, "api");
            // OMP's resolved compat applies the guard for Chat Completions. OpenRouter
            // can use that transport depending on its own environment, so reject an
            // image-stripping route unless it explicitly uses pi-native.
            return api != null && (Text(model, "transport") == "pi-native" ||
                api is not ("openai-completions" or "openrouter") ||
                Property(Property(model, "compat"), "stripImageInput").ValueKind != JsonValueKind.True);
        }
        return false;
    }

    private static string? UpstreamPin(JsonElement model)
    {
        var compat = Property(model, "compat");
        return PinnedUpstream(compat, "vercelGatewayRouting") ?? PinnedUpstream(compat, "openRouterRouting");
    }

    private static string? PinnedUpstream(JsonElement compat, string routing)
    {
        var only = Property(Property(compat, routing), "only");
        if (only.ValueKind != JsonValueKind.Array || only.GetArrayLength() != 1 || only[0].ValueKind != JsonValueKind.String)
            return null;
        var upstream = only[0].GetString();
        return string.IsNullOrEmpty(upstream) ? null : upstream;
    }

    private static JsonElement Property(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value) ? value : default;

    private static string? Text(JsonElement obj, string name) =>
        Property(obj, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static bool TextEquals(JsonElement obj, string name, string expected) =>
        Property(obj, name) is { ValueKind: JsonValueKind.String } value && value.ValueEquals(expected);

    private static int Integer(JsonElement obj, string name) =>
        Property(obj, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out int number)
            ? number : -1;

    private static ProviderResult MetadataError(string message, ProviderResult command) =>
        new(false, string.IsNullOrWhiteSpace(command.Diagnostics)
            ? message : $"{message}\n\n{command.Diagnostics.Trim()}");
}
