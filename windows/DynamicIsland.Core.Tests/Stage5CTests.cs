using System.Globalization;
using DynamicIsland.Core;

namespace DynamicIsland.Core.Tests;

public class Stage5CTests
{
    [Fact]
    public void Stage5CDefaultsKeepInternetAndSensitiveModulesOff()
    {
        var settings = new Stage5CSettings();

        Assert.False(settings.AgentStatusEnabled);
        Assert.False(settings.AssistantRememberChat);
        Assert.False(settings.TerminalEnabled);
        Assert.True(settings.ScreenshotEnabled);
        Assert.False(settings.TickerEnabled);
        Assert.False(settings.AssistantEnabled);
        Assert.False(settings.PluginsEnabled);
    }

    [Fact]
    public void AgentStatusReadsUsageAndPermissionRequest()
    {
        var json = """
        {
          "tool": "Claude Code",
          "state": "waiting",
          "used": 120000,
          "limit": 200000,
          "request": { "id": "req-1", "summary": "Izinkan ubah Program.cs", "detail": "Edit berkas", "can_always": true }
        }
        """;

        var snapshot = AgentStatusParser.Parse(json);

        Assert.NotNull(snapshot);
        Assert.Equal("Claude Code", snapshot!.Tool);
        Assert.Equal("waiting", snapshot.State);
        Assert.Equal(120000, snapshot.Used);
        Assert.Equal(200000, snapshot.Limit);
        Assert.Equal("req-1", snapshot.Request!.Id);
        Assert.Equal("Izinkan ubah Program.cs", snapshot.Request.Summary);
        Assert.True(snapshot.Request.CanAlways);
    }

    [Fact]
    public void AgentStatusReadsSessionStepsAndQuestions()
    {
        var json = """
        {
          "tool": "Claude Code",
          "session_id": "s-1",
          "cwd": "C:\\proj\\alpha",
          "state": "waiting",
          "steps": [
            { "tool": "Edit", "summary": "Edit: App.cs", "path": "C:\\proj\\alpha\\App.cs", "added": 3, "removed": 1, "diff": "- var x = 1;\n+ var x = 2;", "at": "2026-11-04T10:00:00Z" }
          ],
          "request": {
            "id": "req-q",
            "summary": "Pilih langkah",
            "questions": [
              {
                "question": "Mau apa?",
                "header": "Pilihan",
                "multiSelect": false,
                "options": [ { "label": "A", "description": "opsi A" }, { "label": "B" } ]
              }
            ]
          }
        }
        """;

        var snapshot = AgentStatusParser.Parse(json);

        Assert.NotNull(snapshot);
        Assert.Equal("s-1", snapshot!.SessionId);
        Assert.Equal("C:\\proj\\alpha", snapshot.Cwd);
        var step = Assert.Single(snapshot.Steps!);
        Assert.Equal("Edit: App.cs", step.Summary);
        Assert.Equal(3, step.Added);
        Assert.Equal(1, step.Removed);
        Assert.Contains("+ var x = 2;", step.Diff);
        var question = Assert.Single(snapshot.Request!.Questions!);
        Assert.Equal("Mau apa?", question.Question);
        Assert.Equal(2, question.Options.Count);
        Assert.Equal("opsi A", question.Options[0].Description);
        Assert.False(question.MultiSelect);
    }

    [Fact]
    public void AgentSessionStoreKeepsSessionsSeparateAndAnswersPerRequest()
    {
        var folder = Path.Combine(Path.GetTempPath(), "island-sessions-" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(AgentSessionStore.StatusPathFor(folder, "s 1"), """
            { "tool": "Claude Code", "session_id": "s 1", "state": "working" }
            """);
            File.WriteAllText(AgentSessionStore.StatusPathFor(folder, "s-2"), """
            { "tool": "Claude Code", "session_id": "s-2", "state": "waiting",
              "request": { "id": "req-2", "summary": "Izinkan" } }
            """);
            File.WriteAllText(AgentSessionStore.ResponsePathFor(folder, "req-0"), "{}");

            var sessions = AgentSessionStore.ReadAll(folder);

            Assert.Equal(2, sessions.Count);
            Assert.Contains(sessions, session => session.SessionId == "s 1");
            Assert.Contains(sessions, session => session.Request?.Id == "req-2");
            Assert.Equal("a_b_c", AgentSessionStore.SafeName("a/b c"));

            Assert.True(AgentSessionStore.Respond(
                folder,
                "req-2",
                approved: true,
                answers: new Dictionary<string, string> { ["Mau apa?"] = "A" }));

            var response = File.ReadAllText(AgentSessionStore.ResponsePathFor(folder, "req-2"));
            Assert.Contains("req-2", response);
            Assert.Contains("\"approved\":true", response);
            Assert.Contains("Mau apa?", response);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AgentStatusRejectsMissingOrMalformedPayload()
    {
        Assert.Null(AgentStatusParser.Parse(null));
        Assert.Null(AgentStatusParser.Parse("bukan json"));
        Assert.Null(AgentStatusParser.Parse("[]"));
    }

    [Fact]
    public void AgentResponseGoesNextToTheStatusFile()
    {
        var folder = Path.Combine(Path.GetTempPath(), "island-agent-" + Guid.NewGuid().ToString("N"));
        var status = Path.Combine(folder, "agent-status.json");

        try
        {
            Assert.True(AgentStatusFile.Respond(status, "req-9", approved: false, always: false));

            var response = Path.Combine(folder, AgentStatusFile.ResponseName);
            Assert.True(File.Exists(response));

            var json = File.ReadAllText(response);
            Assert.Contains("req-9", json);
            Assert.Contains("\"approved\":false", json);
            Assert.Contains("\"always\":false", json);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void TerminalCatalogOnlyKeepsNamedAndRegisteredCommands()
    {
        var json = """
        [
          { "Name": "Build", "FileName": "dotnet", "Arguments": "build", "Confirm": true },
          { "Name": "", "FileName": "cmd.exe" },
          { "Name": "Kosong", "FileName": "" }
        ]
        """;

        var commands = TerminalCatalog.Parse(json);

        Assert.Single(commands);
        Assert.Equal("Build", commands[0].Name);
        Assert.Equal("dotnet", commands[0].FileName);
        Assert.True(commands[0].Confirm);
        Assert.Null(TerminalCatalog.Find(commands, "tidak ada"));
        Assert.Equal("Build", TerminalCatalog.Find(commands, "build")!.Name);
    }

    [Fact]
    public void TickerParsesRssAndAtomAndRejectsJunk()
    {
        var rss = """
        <rss><channel>
          <item><title>Harga beras turun</title><link>https://example.com/a</link></item>
          <item><title> </title></item>
        </channel></rss>
        """;

        var atom = """
        <feed xmlns="http://www.w3.org/2005/Atom">
          <entry><title>Atom satu</title><link href="https://example.com/b" /></entry>
        </feed>
        """;

        Assert.Equal("Harga beras turun", Assert.Single(TickerFeed.Parse(rss)).Title);
        Assert.Equal("https://example.com/b", Assert.Single(TickerFeed.Parse(atom)).Link);
        Assert.Empty(TickerFeed.Parse("<bukan>"));
        Assert.Empty(TickerFeed.Parse(""));
    }

    [Fact]
    public void TickerRequiresHttpAndRefreshesOnSchedule()
    {
        Assert.True(TickerFeed.ValidUrl("https://example.com/rss"));
        Assert.False(TickerFeed.ValidUrl("ftp://example.com/rss"));
        Assert.False(TickerFeed.ValidUrl("bukan url"));

        var now = DateTimeOffset.Parse("2026-11-03T12:00:00+07:00", CultureInfo.InvariantCulture);
        Assert.True(TickerFeed.ShouldRefresh(null, now, enabled: true));
        Assert.False(TickerFeed.ShouldRefresh(now.AddMinutes(-5), now, enabled: true));
        Assert.True(TickerFeed.ShouldRefresh(now.AddMinutes(-20), now, enabled: true));
        Assert.False(TickerFeed.ShouldRefresh(null, now, enabled: false));
    }

    [Fact]
    public void AssistantOnlyAllowsHttpsOrLoopback()
    {
        Assert.True(AssistantRules.ValidEndpoint("https://api.example.com/v1/chat/completions"));
        Assert.True(AssistantRules.ValidEndpoint("http://localhost:11434/v1/chat/completions"));
        Assert.False(AssistantRules.ValidEndpoint("http://api.example.com/v1/chat"));
        Assert.False(AssistantRules.ValidEndpoint("bukan url"));
    }

    [Fact]
    public void AssistantRequestCarriesTheQuestionWithoutASecret()
    {
        var json = AssistantRules.BuildRequest("Apa itu C#?", "model-lokal");

        Assert.Contains("Apa itu C#?", json);
        Assert.Contains("model-lokal", json);
        Assert.DoesNotContain("api_key", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sk-", json);
    }

    [Fact]
    public void AssistantProvidersCoverCloudAndLocalModels()
    {
        var openAi = AssistantProviders.Find("openai");
        var local = AssistantProviders.Find("ollama");

        Assert.NotNull(openAi);
        Assert.NotNull(local);
        Assert.True(openAi!.RequiresKey);
        Assert.False(local!.RequiresKey);
        Assert.Equal(openAi, AssistantProviders.MatchEndpoint(" https://api.openai.com/v1/chat/completions/ "));
        Assert.Null(AssistantProviders.MatchEndpoint("https://example.com/custom"));

        var cloudRequest = AssistantRules.BuildRequest(openAi, "Halo", null, "kunci");
        var localRequest = AssistantRules.BuildRequest(local, "Halo", null, string.Empty);

        Assert.Equal("Bearer kunci", cloudRequest.Headers["Authorization"]);
        Assert.False(localRequest.Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public void AssistantBuildsNativeAnthropicAndGeminiRequests()
    {
        var claude = AssistantProviders.Find("claude")!;
        var anthropic = AssistantRules.BuildRequest(claude, "Halo", null, "kunci-uji");

        Assert.Equal("https://api.anthropic.com/v1/messages", anthropic.Url);
        Assert.Equal("kunci-uji", anthropic.Headers["x-api-key"]);
        Assert.Equal("2023-06-01", anthropic.Headers["anthropic-version"]);
        Assert.Contains("claude-sonnet-4-5", anthropic.Body);
        Assert.Contains("max_tokens", anthropic.Body);

        var gemini = AssistantRules.BuildRequest(AssistantProviders.Find("gemini")!, "Halo", "gemini-2.5-flash", "kunci uji");

        Assert.Contains(":generateContent?key=kunci%20uji", gemini.Url);
        Assert.Contains("system_instruction", gemini.Body);
        Assert.Contains("contents", gemini.Body);
        Assert.Empty(gemini.Headers);
    }

    [Fact]
    public void AssistantKeepsConversationContextForEveryProtocol()
    {
        var history = new[]
        {
            new AssistantMessage("user", "Halo"),
            new AssistantMessage("assistant", "Hai juga"),
            new AssistantMessage("user", "Lanjut"),
        };

        var openAi = AssistantRules.BuildRequest(AssistantProviders.Find("openai")!, history, null, "kunci");
        var anthropic = AssistantRules.BuildRequest(AssistantProviders.Find("claude")!, history, null, "kunci");
        var gemini = AssistantRules.BuildRequest(AssistantProviders.Find("gemini")!, history, null, "kunci");

        Assert.Contains("Hai juga", openAi.Body);
        Assert.Contains("Lanjut", openAi.Body);
        Assert.Contains("\"role\":\"assistant\"", openAi.Body);

        Assert.Contains("Hai juga", anthropic.Body);
        Assert.Contains("\"role\":\"assistant\"", anthropic.Body);

        Assert.Contains("Hai juga", gemini.Body);
        Assert.Contains("\"role\":\"model\"", gemini.Body);
    }

    [Fact]
    public void AssistantChatStoreKeepsTheLastMessagesAndClears()
    {
        var folder = Path.Combine(Path.GetTempPath(), "island-chat-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(folder, "chat.json");

        try
        {
            var messages = Enumerable.Range(0, 45)
                .Select(index => new AssistantMessage(index % 2 == 0 ? "user" : "assistant", $"pesan-{index}"))
                .ToList();

            Assert.True(AssistantChatStore.Save(messages, file));
            var loaded = AssistantChatStore.Load(file);

            Assert.Equal(AssistantChatStore.MaxMessages, loaded.Count);
            Assert.Equal("pesan-5", loaded[0].Content);
            Assert.Equal("pesan-44", loaded[^1].Content);

            AssistantChatStore.Clear(file);
            Assert.Empty(AssistantChatStore.Load(file));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AssistantReadsAllProviderAnswers()
    {
        var openAi = """
        { "choices": [ { "message": { "content": "jawaban OpenAI" } } ] }
        """;
        var anthropic = """
        { "content": [ { "type": "text", "text": "jawaban Claude" } ] }
        """;
        var gemini = """
        { "candidates": [ { "content": { "parts": [ { "text": "jawaban Gemini" } ] } } ] }
        """;

        Assert.Equal("jawaban OpenAI", AssistantRules.ReadAnswer(AssistantProtocol.OpenAi, openAi));
        Assert.Equal("jawaban Claude", AssistantRules.ReadAnswer(AssistantProtocol.Anthropic, anthropic));
        Assert.Equal("jawaban Gemini", AssistantRules.ReadAnswer(AssistantProtocol.Gemini, gemini));
    }

    [Fact]
    public void PluginManifestIsRejectedForUnknownPermissions()
    {
        var allowed = """
        { "id": "cuaca", "name": "Cuaca", "version": "1.0.0", "entry": "Cuaca.dll",
          "permissions": ["activity.show"] }
        """;

        var denied = """
        { "id": "jahat", "name": "Jahat", "entry": "Jahat.dll",
          "permissions": ["filesystem.read"] }
        """;

        var manifest = PluginCatalog.Parse(allowed);

        Assert.NotNull(manifest);
        Assert.Equal("cuaca", manifest!.Id);
        Assert.Contains("activity.show", manifest.Permissions);
        Assert.Null(PluginCatalog.Parse(denied));
        Assert.Null(PluginCatalog.Parse("{}"));
    }
}
