using System.Text.Json;
using System.Xml.Linq;

namespace DynamicIsland.Core;

/// <summary>
/// Preferensi modul Tahap 5c. Fitur yang butuh internet atau data sensitif
/// selalu mati secara bawaan.
/// </summary>
public sealed record Stage5CSettings(
    bool AgentStatusEnabled = false,
    bool TerminalEnabled = false,
    bool ScreenshotEnabled = true,
    bool TickerEnabled = false,
    string? TickerUrl = null,
    bool AssistantEnabled = false,
    bool AssistantRememberChat = false,
    string? AssistantEndpoint = null,
    string? AssistantModel = null,
    bool PluginsEnabled = false);

// --- Status agen AI coding (5c.13) ---

/// <summary>Satu opsi jawaban untuk pertanyaan agen.</summary>
public sealed record AgentOption(string Label, string? Description = null);

/// <summary>Pertanyaan AskUserQuestion yang bisa dijawab dari kapsul.</summary>
public sealed record AgentQuestion(
    string Question,
    string Header,
    IReadOnlyList<AgentOption> Options,
    bool MultiSelect = false);

/// <summary>Satu langkah kerja sesi agen, termasuk perubahan berkas bila ada.</summary>
public sealed record AgentStep(
    string Tool,
    string Summary,
    string? Path = null,
    int Added = 0,
    int Removed = 0,
    DateTimeOffset? At = null,
    string? Diff = null);

/// <summary>Satu permintaan izin atau pertanyaan dari alat agen.</summary>
public sealed record AgentRequest(
    string Id,
    string Summary,
    string? Detail = null,
    bool CanAlways = false,
    IReadOnlyList<AgentQuestion>? Questions = null);

/// <summary>Status satu sesi alat agen; tidak pernah memakai kunci API atau jaringan.</summary>
public sealed record AgentSnapshot(
    string Tool,
    string State,
    int? Used = null,
    int? Limit = null,
    AgentRequest? Request = null,
    DateTimeOffset? UpdatedAt = null,
    string? SessionId = null,
    string? Cwd = null,
    IReadOnlyList<AgentStep>? Steps = null);

/// <summary>
/// Membaca status agen dari JSON lokal yang ditulis alat pengguna sendiri.
/// Format longgar supaya alat berbeda bisa mengisi sebagian saja.
/// </summary>
public static class AgentStatusFile
{
    public const string ResponseName = "agent-response.json";

    public static string DefaultPath => Environment.GetEnvironmentVariable("ISLAND_AGENT_STATUS") is { Length: > 0 } custom
        ? custom
        : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DynamicIsland",
            "agent-status.json");

    public static string ResponsePathFor(string statusPath) =>
        Path.Combine(Path.GetDirectoryName(statusPath) ?? ".", ResponseName);

    public static AgentSnapshot? Read(string? path = null)
    {
        try
        {
            var file = path ?? DefaultPath;
            if (!File.Exists(file)) return null;

            return AgentStatusParser.Parse(File.ReadAllText(file));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Menulis jawaban setuju/tolak ke berkas yang dibaca alat agen.</summary>
    public static bool Respond(string statusPath, string requestId, bool approved, bool always = false)
    {
        try
        {
            var file = ResponsePathFor(statusPath);
            var folder = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            File.WriteAllText(file, JsonSerializer.Serialize(new
            {
                request_id = requestId,
                approved,
                always,
                answered_at = DateTimeOffset.Now,
            }));

            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>
/// Menyimpan satu berkas per sesi Claude Code di folder <c>agents</c>. Sesi
/// terpisah supaya beberapa terminal bisa berjalan bersamaan tanpa saling
/// menimpa, dan jawaban izin memakai berkas per permintaan.
/// </summary>
public static class AgentSessionStore
{
    public const string FolderName = "agents";

    public static string DefaultDirectory => Environment.GetEnvironmentVariable("ISLAND_AGENT_DIR") is { Length: > 0 } custom
        ? custom
        : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DynamicIsland",
            FolderName);

    public static string DirectoryFor(string? path) =>
        string.IsNullOrWhiteSpace(path) ? DefaultDirectory : path;

    public static string SafeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "session";

        var chars = value.Trim().Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_').ToArray();
        var safe = new string(chars);
        return safe.Length == 0 ? "session" : safe;
    }

    public static string StatusPathFor(string directory, string? sessionId) =>
        Path.Combine(directory, SafeName(sessionId) + ".json");

    public static string ResponsePathFor(string directory, string requestId) =>
        Path.Combine(directory, "response-" + SafeName(requestId) + ".json");

    /// <summary>Membaca semua sesi; berkas jawaban diabaikan.</summary>
    public static IReadOnlyList<AgentSnapshot> ReadAll(string? directory = null)
    {
        var dir = DirectoryFor(directory);
        var sessions = new List<AgentSnapshot>();

        try
        {
            if (!Directory.Exists(dir)) return sessions;

            foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith("response-", StringComparison.OrdinalIgnoreCase)) continue;

                var snapshot = ReadFile(file);
                if (snapshot is not null) sessions.Add(snapshot);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DirectoryNotFoundException)
        {
            return sessions;
        }

        return sessions;
    }

    public static AgentSnapshot? ReadFile(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return AgentStatusParser.Parse(reader.ReadToEnd());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Menulis jawaban untuk satu permintaan, termasuk jawaban pertanyaan.</summary>
    public static bool Respond(
        string directory,
        string requestId,
        bool approved,
        bool always = false,
        IReadOnlyDictionary<string, string>? answers = null,
        bool fallback = false)
    {
        try
        {
            Directory.CreateDirectory(directory);

            var file = ResponsePathFor(directory, requestId);
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new
            {
                request_id = requestId,
                approved,
                always,
                answers,
                fallback,
                answered_at = DateTimeOffset.Now,
            }));
            File.Move(temp, file, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

public static class AgentStatusParser
{
    public static AgentSnapshot? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        var tool = String(root, "tool") ?? "Agent";
        var state = (String(root, "state") ?? "idle").ToLowerInvariant();

        AgentRequest? request = null;
        if (root.TryGetProperty("request", out var requestElement) && requestElement.ValueKind == JsonValueKind.Object)
        {
            var id = String(requestElement, "id");
            var summary = String(requestElement, "summary");

            if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(summary))
            {
                request = new AgentRequest(
                    id,
                    summary,
                    String(requestElement, "detail"),
                    Bool(requestElement, "can_always"),
                    ParseQuestions(requestElement));
            }
        }

        return new AgentSnapshot(
            tool,
            state,
            Number(root, "used"),
            Number(root, "limit"),
            request,
            DateTimeOffset.TryParse(String(root, "updated_at"), out var updated) ? updated : null,
            String(root, "session_id"),
            String(root, "cwd"),
            ParseSteps(root));
        }
    }

    private static List<AgentStep>? ParseSteps(JsonElement root)
    {
        if (!root.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array) return null;

        var result = new List<AgentStep>();
        foreach (var step in steps.EnumerateArray())
        {
            if (step.ValueKind != JsonValueKind.Object) continue;

            var summary = String(step, "summary");
            if (string.IsNullOrWhiteSpace(summary)) continue;

            result.Add(new AgentStep(
                String(step, "tool") ?? string.Empty,
                summary,
                String(step, "path"),
                Number(step, "added") ?? 0,
                Number(step, "removed") ?? 0,
                DateTimeOffset.TryParse(String(step, "at"), out var at) ? at : null,
                String(step, "diff")));
        }

        return result.Count == 0 ? null : result;
    }

    private static List<AgentQuestion>? ParseQuestions(JsonElement request)
    {
        if (!request.TryGetProperty("questions", out var questions) || questions.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var result = new List<AgentQuestion>();
        foreach (var question in questions.EnumerateArray())
        {
            if (question.ValueKind != JsonValueKind.Object) continue;

            var text = String(question, "question");
            if (string.IsNullOrWhiteSpace(text)) continue;

            var options = new List<AgentOption>();
            if (question.TryGetProperty("options", out var optionArray) && optionArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var option in optionArray.EnumerateArray())
                {
                    if (option.ValueKind == JsonValueKind.String)
                    {
                        var label = option.GetString();
                        if (!string.IsNullOrWhiteSpace(label)) options.Add(new AgentOption(label));
                    }
                    else if (option.ValueKind == JsonValueKind.Object)
                    {
                        var label = String(option, "label");
                        if (!string.IsNullOrWhiteSpace(label)) options.Add(new AgentOption(label, String(option, "description")));
                    }
                }
            }

            result.Add(new AgentQuestion(
                text,
                String(question, "header") ?? text,
                options,
                Bool(question, "multiSelect") || Bool(question, "multi_select")));
        }

        return result.Count == 0 ? null : result;
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : null;

    private static bool Bool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}

// --- Terminal dan otomasi cepat (5c.14) ---

/// <summary>Perintah yang didaftarkan sendiri pengguna; tidak ada sumber luar.</summary>
public sealed record TerminalCommand(string Name, string FileName, string Arguments = "", bool Confirm = true);

public static class TerminalCatalog
{
    public const int MaxCommands = 20;

    public static IReadOnlyList<TerminalCommand> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<TerminalCommand>();

        try
        {
            var loaded = JsonSerializer.Deserialize<List<TerminalCommand>>(json);
            if (loaded is null) return Array.Empty<TerminalCommand>();

            return loaded
                .Where(Valid)
                .Take(MaxCommands)
                .ToList();
        }
        catch (JsonException)
        {
            return Array.Empty<TerminalCommand>();
        }
    }

    public static TerminalCommand? Find(IEnumerable<TerminalCommand>? commands, string name)
    {
        if (commands is null || string.IsNullOrWhiteSpace(name)) return null;

        return commands.FirstOrDefault(command =>
            string.Equals(command.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static bool Valid(TerminalCommand command) =>
        !string.IsNullOrWhiteSpace(command.Name) && !string.IsNullOrWhiteSpace(command.FileName);
}

/// <summary>Daftar perintah lokal di <c>commands.json</c>.</summary>
public sealed class TerminalStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly List<TerminalCommand> items = new();

    public TerminalStore(string? path = null) => FilePath = path ?? DefaultPath;

    public static string DefaultPath => Environment.GetEnvironmentVariable("ISLAND_COMMANDS") is { Length: > 0 } custom
        ? custom
        : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DynamicIsland",
            "commands.json");

    public string FilePath { get; }

    public IReadOnlyList<TerminalCommand> All => items;

    public bool Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return false;

            items.Clear();
            items.AddRange(TerminalCatalog.Parse(File.ReadAllText(FilePath)));
            return items.Count > 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public bool Save()
    {
        try
        {
            var folder = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            File.WriteAllText(FilePath, JsonSerializer.Serialize(items, Options));
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

// --- Ticker opsional (5c.16) ---

public sealed record TickerItem(string Title, string? Link = null, DateTimeOffset? Published = null);

/// <summary>Pembaca RSS/Atom sederhana; hanya judul dan tautan yang diambil.</summary>
public static class TickerFeed
{
    public const int MaxItems = 10;

    public static TimeSpan RefreshInterval { get; } = TimeSpan.FromMinutes(15);

    public static bool ValidUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    public static IReadOnlyList<TickerItem> Parse(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return Array.Empty<TickerItem>();

        try
        {
            var document = XDocument.Parse(xml);
            var nodes = document.Descendants()
                .Where(element => element.Name.LocalName is "item" or "entry");

            var items = new List<TickerItem>();

            foreach (var node in nodes)
            {
                var title = node.Elements().FirstOrDefault(element => element.Name.LocalName == "title")?.Value.Trim();
                if (string.IsNullOrWhiteSpace(title)) continue;

                var link = node.Elements().FirstOrDefault(element => element.Name.LocalName == "link")?.Value.Trim();
                if (string.IsNullOrWhiteSpace(link))
                {
                    link = node.Elements().FirstOrDefault(element => element.Name.LocalName == "link")
                        ?.Attribute("href")?.Value;
                }

                var publishedText = node.Elements()
                    .FirstOrDefault(element => element.Name.LocalName is "pubDate" or "updated" or "published")?.Value;

                items.Add(new TickerItem(
                    title,
                    string.IsNullOrWhiteSpace(link) ? null : link,
                    DateTimeOffset.TryParse(publishedText, out var published) ? published : null));

                if (items.Count >= MaxItems) break;
            }

            return items;
        }
        catch (System.Xml.XmlException)
        {
            return Array.Empty<TickerItem>();
        }
    }

    public static bool ShouldRefresh(DateTimeOffset? lastFetch, DateTimeOffset now, bool enabled) =>
        enabled && (lastFetch is null || now - lastFetch >= RefreshInterval);
}

// --- Asisten AI opsional (5c.17) ---

public enum AssistantProtocol
{
    OpenAi,
    Anthropic,
    Gemini,
}

/// <summary>Satu penyedia chat yang bisa dipilih di jendela asisten.</summary>
public sealed record AssistantProvider(
    string Id,
    string Name,
    AssistantProtocol Protocol,
    string Endpoint,
    string DefaultModel,
    bool RequiresKey);

/// <summary>Permintaan siap kirim: URL, body, dan header tanpa menyimpan kunci.</summary>
public sealed record AssistantRequest(string Url, string Body, IReadOnlyDictionary<string, string> Headers);

/// <summary>Satu giliran percakapan yang dikirim ke penyedia.</summary>
public sealed record AssistantMessage(string Role, string Content);

/// <summary>
/// Riwayat chat lokal yang hanya aktif bila pengguna menyalakannya. Kunci API
/// tidak pernah ikut disimpan.
/// </summary>
public static class AssistantChatStore
{
    public const int MaxMessages = 40;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static string DefaultPath => Environment.GetEnvironmentVariable("ISLAND_ASSISTANT_CHAT") is { Length: > 0 } custom
        ? custom
        : Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DynamicIsland",
            "assistant-chat.json");

    public static IReadOnlyList<AssistantMessage> Load(string? path = null)
    {
        var file = path ?? DefaultPath;
        try
        {
            if (!File.Exists(file)) return Array.Empty<AssistantMessage>();

            var messages = JsonSerializer.Deserialize<List<AssistantMessage>>(File.ReadAllText(file), Options);
            if (messages is null) return Array.Empty<AssistantMessage>();

            return messages
                .Where(Valid)
                .TakeLast(MaxMessages)
                .ToList();
        }
        catch
        {
            return Array.Empty<AssistantMessage>();
        }
    }

    public static bool Save(IEnumerable<AssistantMessage> messages, string? path = null)
    {
        var file = path ?? DefaultPath;
        try
        {
            var trimmed = messages
                .Where(Valid)
                .TakeLast(MaxMessages)
                .ToList();

            Directory.CreateDirectory(Path.GetDirectoryName(file) ?? ".");
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(trimmed, Options));
            File.Move(temp, file, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void Clear(string? path = null)
    {
        try
        {
            File.Delete(path ?? DefaultPath);
        }
        catch
        {
            // Riwayat yang gagal dihapus tidak boleh menghentikan app.
        }
    }

    private static bool Valid(AssistantMessage message) =>
        !string.IsNullOrWhiteSpace(message.Content) &&
        (string.Equals(message.Role, "user", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase));
}

public static class AssistantProviders
{
    public static IReadOnlyList<AssistantProvider> All { get; } = new[]
    {
        new AssistantProvider("openai", "OpenAI", AssistantProtocol.OpenAi,
            "https://api.openai.com/v1/chat/completions", "gpt-4o-mini", true),
        new AssistantProvider("claude", "Claude", AssistantProtocol.Anthropic,
            "https://api.anthropic.com/v1/messages", "claude-sonnet-4-5", true),
        new AssistantProvider("gemini", "Gemini", AssistantProtocol.Gemini,
            "https://generativelanguage.googleapis.com/v1beta/models", "gemini-2.5-flash", true),
        new AssistantProvider("deepseek", "DeepSeek", AssistantProtocol.OpenAi,
            "https://api.deepseek.com/chat/completions", "deepseek-chat", true),
        new AssistantProvider("qwen", "Qwen", AssistantProtocol.OpenAi,
            "https://dashscope-intl.aliyuncs.com/compatible-mode/v1/chat/completions", "qwen-plus", true),
        new AssistantProvider("moonshot", "Moonshot", AssistantProtocol.OpenAi,
            "https://api.moonshot.cn/v1/chat/completions", "moonshot-v1-8k", true),
        new AssistantProvider("ollama", "Ollama (lokal)", AssistantProtocol.OpenAi,
            "http://localhost:11434/v1/chat/completions", "llama3.2", false),
        new AssistantProvider("lmstudio", "LM Studio (lokal)", AssistantProtocol.OpenAi,
            "http://localhost:1234/v1/chat/completions", "local-model", false),
    };

    public static AssistantProvider Default => All[0];

    public static AssistantProvider? Find(string? id) =>
        All.FirstOrDefault(provider => string.Equals(provider.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Menebak penyedia dari endpoint yang tersimpan di pengaturan.</summary>
    public static AssistantProvider? MatchEndpoint(string? endpoint)
    {
        var normalized = endpoint?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(normalized)) return null;

        return All.FirstOrDefault(provider =>
            string.Equals(provider.Endpoint.TrimEnd('/'), normalized, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Aturan asisten: hanya endpoint http(s), hanya dikirim saat pengguna menekan
/// kirim, dan kunci disimpan di luar berkas pengaturan oleh App.
/// </summary>
public static class AssistantRules
{
    private const string SystemPrompt = "Jawab singkat dalam bahasa pengguna. Jangan mengarang.";

    public static bool ValidEndpoint(string? endpoint) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps ||
         (uri.Scheme == Uri.UriSchemeHttp && (uri.IsLoopback || uri.Host == "localhost")));

    public static string BuildRequest(string question, string? model = null) =>
        JsonSerializer.Serialize(new
        {
            model = string.IsNullOrWhiteSpace(model) ? "gpt-4o-mini" : model.Trim(),
            messages = new[]
            {
                new { role = "system", content = SystemPrompt },
                new { role = "user", content = question.Trim() },
            },
        });

    public static AssistantRequest BuildRequest(AssistantProvider provider, string question, string? model, string? key) =>
        BuildRequest(provider, new[] { new AssistantMessage("user", question.Trim()) }, model, key);

    /// <summary>Membangun body dengan riwayat percakapan agar konteks tidak hilang.</summary>
    public static AssistantRequest BuildRequest(
        AssistantProvider provider,
        IReadOnlyList<AssistantMessage> messages,
        string? model,
        string? key)
    {
        var modelName = string.IsNullOrWhiteSpace(model) ? provider.DefaultModel : model.Trim();
        var history = messages
            .Where(message => !string.IsNullOrWhiteSpace(message.Content))
            .Select(message => new AssistantMessage(
                string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "assistant" : "user",
                message.Content.Trim()))
            .ToList();

        if (provider.Protocol == AssistantProtocol.Anthropic)
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["x-api-key"] = key ?? string.Empty,
                ["anthropic-version"] = "2023-06-01",
            };

            var body = JsonSerializer.Serialize(new
            {
                model = modelName,
                max_tokens = 1024,
                system = SystemPrompt,
                messages = history.Select(message => new { role = message.Role, content = message.Content }),
            });

            return new AssistantRequest(provider.Endpoint, body, headers);
        }

        if (provider.Protocol == AssistantProtocol.Gemini)
        {
            var baseUrl = provider.Endpoint.TrimEnd('/');
            var url = baseUrl.Contains(":generateContent", StringComparison.OrdinalIgnoreCase)
                ? baseUrl
                : $"{baseUrl}/{Uri.EscapeDataString(modelName)}:generateContent";

            if (!string.IsNullOrEmpty(key))
            {
                url += (url.Contains('?') ? "&" : "?") + "key=" + Uri.EscapeDataString(key);
            }

            var body = JsonSerializer.Serialize(new
            {
                system_instruction = new { parts = new[] { new { text = SystemPrompt } } },
                contents = history.Select(message => new
                {
                    role = message.Role == "assistant" ? "model" : "user",
                    parts = new[] { new { text = message.Content } },
                }),
            });

            return new AssistantRequest(url, body, new Dictionary<string, string>());
        }

        var openAiHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(key)) openAiHeaders["Authorization"] = "Bearer " + key.Trim();

        var openAiBody = JsonSerializer.Serialize(new
        {
            model = modelName,
            messages = new[] { new { role = "system", content = SystemPrompt } }
                .Concat(history.Select(message => new { role = message.Role, content = message.Content })),
        });

        return new AssistantRequest(provider.Endpoint, openAiBody, openAiHeaders);
    }

    /// <summary>Membaca jawaban dari format OpenAI, Anthropic, atau Gemini.</summary>
    public static string? ReadAnswer(AssistantProtocol protocol, string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        return protocol switch
        {
            AssistantProtocol.Anthropic => ReadAnthropic(root),
            AssistantProtocol.Gemini => ReadGemini(root),
            _ => ReadOpenAi(root),
        };
    }

    public static string? ReadAnswer(string json) => ReadAnswer(AssistantProtocol.OpenAi, json);

    private static string? ReadOpenAi(JsonElement root)
    {
        if (!root.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0)
        {
            return null;
        }

        var first = choices[0];
        if (!first.TryGetProperty("message", out var message) ||
            !message.TryGetProperty("content", out var content) ||
            content.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return content.GetString();
    }

    private static string? ReadAnthropic(JsonElement root)
    {
        if (!root.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var text = new System.Text.StringBuilder();
        foreach (var part in content.EnumerateArray())
        {
            if (part.TryGetProperty("type", out var type) && type.GetString() == "text" &&
                part.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String)
            {
                text.Append(value.GetString());
            }
        }

        return text.Length == 0 ? null : text.ToString();
    }

    private static string? ReadGemini(JsonElement root)
    {
        if (!root.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() == 0)
        {
            return null;
        }

        var first = candidates[0];
        if (!first.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var text = new System.Text.StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String)
            {
                text.Append(value.GetString());
            }
        }

        return text.Length == 0 ? null : text.ToString();
    }
}

// --- SDK plugin (5c.18) ---

/// <summary>Izin yang boleh diminta plugin. Di luar daftar ini plugin ditolak.</summary>
public static class PluginPermissions
{
    public static IReadOnlySet<string> Allowed { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "activity.show",
        "ui.notify",
    };
}

public sealed record PluginManifest(
    string Id,
    string Name,
    string Version,
    string EntryPoint,
    IReadOnlyList<string> Permissions);

/// <summary>Kontrak plugin; plugin berjalan di proses ini dengan izin yang dideklarasikan.</summary>
public interface IIslandPlugin
{
    string Id { get; }

    void Start(IPluginContext context);

    void Shutdown();
}

public interface IPluginContext
{
    void Show(string title, string? subtitle = null);
}

public static class PluginCatalog
{
    public const string ManifestName = "plugin.json";

    public static PluginManifest? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            var id = Text(root, "id");
            var name = Text(root, "name");
            var version = Text(root, "version") ?? "1.0.0";
            var entry = Text(root, "entry") ?? string.Empty;
            var permissions = new List<string>();

            if (root.TryGetProperty("permissions", out var permissionElement) &&
                permissionElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in permissionElement.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String) permissions.Add(item.GetString()!);
                }
            }

            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name)) return null;

            if (permissions.Any(permission => !PluginPermissions.Allowed.Contains(permission))) return null;

            return new PluginManifest(id, name, version, entry, permissions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Membaca semua manifest valid di folder plugin.</summary>
    public static IReadOnlyList<PluginManifest> Discover(string folder)
    {
        if (!Directory.Exists(folder)) return Array.Empty<PluginManifest>();

        var manifests = new List<PluginManifest>();

        foreach (var file in Directory.EnumerateFiles(folder, ManifestName, SearchOption.AllDirectories))
        {
            try
            {
                var manifest = Parse(File.ReadAllText(file));
                if (manifest is not null) manifests.Add(manifest);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Manifest rusak dilewati; plugin lain tetap jalan.
            }
        }

        return manifests;
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
