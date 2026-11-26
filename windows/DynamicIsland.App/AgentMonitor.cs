using System.IO;
using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.App;

/// <summary>Satu sesi yang tampil sebagai chip di kartu agen.</summary>
public sealed record AgentSessionChip(string Id, string Label, string State, bool HasRequest, bool IsSelected)
{
    private static readonly SolidColorBrush[] Dots =
    {
        Make(0x9F, 0x43, 0x2A),
        Make(0x4C, 0x8B, 0xF5),
        Make(0x4C, 0xAF, 0x50),
        Make(0xA8, 0x6C, 0xE8),
        Make(0xE0, 0x6C, 0x9A),
        Make(0x2E, 0xA8, 0xA8),
        Make(0xD4, 0xA0, 0x2A),
    };

    public string ActionId => "agent.select:" + Id;

    public string Marker => HasRequest ? "!" : IsSelected ? "•" : "·";

    /// <summary>Warna stabil per sesi, seperti pil berwarna di Coucou.</summary>
    public Brush Dot
    {
        get
        {
            var hash = 17;
            foreach (var character in Id) hash = unchecked(hash * 31 + character);
            return Dots[(hash & int.MaxValue) % Dots.Length];
        }
    }

    private static SolidColorBrush Make(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Status agen AI coding (seperti Coucou): membaca satu berkas per sesi,
/// bereaksi instan lewat FileSystemWatcher, dan menampilkan kartu persetujuan
/// interaktif. Tanpa kunci API dan tanpa panggilan internet eksternal.
/// </summary>
public sealed class AgentMonitor : IDisposable
{
    public const string ActivityIdPrefix = "agent:";

    private readonly IslandController controller;
    private readonly Dispatcher dispatcher;
    private readonly DispatcherTimer timer;
    private readonly IslandText text;
    private readonly string directory;
    private readonly Dictionary<string, AgentSnapshot> sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> questionIndexes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, string>> answers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<int>> multiSelections = new(StringComparer.Ordinal);
    private readonly HashSet<string> answeredRequests = new(StringComparer.Ordinal);
    private readonly HashSet<string> seenRequests = new(StringComparer.Ordinal);
    private readonly HashSet<string> activeSessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> startedAt = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FinishedActivity> finished = new(StringComparer.Ordinal);

    private FileSystemWatcher? watcher;
    private string? selectedSessionId;

    private sealed record FinishedActivity(Activity Activity, DateTimeOffset Until);

    public AgentMonitor(IslandController controller, Dispatcher dispatcher, IslandText? text = null, string? directory = null)
    {
        this.controller = controller;
        this.dispatcher = dispatcher;
        this.text = text ?? IslandText.Default;
        this.directory = AgentSessionStore.DirectoryFor(directory);

        timer = new DispatcherTimer(
            TimeSpan.FromSeconds(2),
            DispatcherPriority.Background,
            (_, _) => Poll(),
            dispatcher);

        InitWatcher();
    }

    public bool Enabled { get; set; }

    public IReadOnlyList<AgentSessionChip> Sessions { get; private set; } = Array.Empty<AgentSessionChip>();

    /// <summary>Dipanggil setiap daftar sesi berubah; dipakai untuk chip di kartu.</summary>
    public event Action<IReadOnlyList<AgentSessionChip>>? SessionsChanged;

    /// <summary>Dipanggil saat pengguna membuka diff penuh dari kartu agen.</summary>
    public event Action<string, string>? DiffRequested;

    public static string ActivityIdFor(string? sessionId) =>
        ActivityIdPrefix + AgentSessionStore.SafeName(sessionId);

    public void Start()
    {
        timer.Start();
        if (watcher is not null) watcher.EnableRaisingEvents = true;
        Poll();
    }

    /// <summary>Menjawab permintaan izin atau pertanyaan pada sesi yang dipilih.</summary>
    public void Respond(bool approved, bool always = false, IReadOnlyDictionary<string, string>? answers = null)
    {
        if (selectedSessionId is null || !sessions.TryGetValue(selectedSessionId, out var snapshot)) return;
        if (snapshot.Request is not { } request) return;

        if (!AgentSessionStore.Respond(directory, request.Id, approved, always, answers))
        {
            Log.Write($"agen: jawaban {request.Id} gagal ditulis; kartu tetap terbuka");
            return;
        }

        var answer = approved
            ? (answers is { Count: > 0 } ? "dijawab" : always ? "selalu diizinkan" : "disetujui")
            : "ditolak";
        Log.Write($"agen: {selectedSessionId} permintaan {request.Id} {answer}");

        ClearRequest(selectedSessionId, request.Id);
        Poll();
    }

    /// <summary>Menjawab pilihan AskUserQuestion yang sedang tampil.</summary>
    public void Answer(string actionId)
    {
        if (selectedSessionId is null || !sessions.TryGetValue(selectedSessionId, out var snapshot)) return;
        if (snapshot.Request?.Questions is not { Count: > 0 } questions) return;

        var parts = actionId.Split(':');
        if (parts.Length < 3 || !int.TryParse(parts[1], out var questionIndex) || !int.TryParse(parts[2], out var optionIndex))
        {
            return;
        }

        if (questionIndex < 0 || questionIndex >= questions.Count) return;
        var question = questions[questionIndex];
        if (optionIndex < 0 || optionIndex >= question.Options.Count) return;

        if (question.MultiSelect)
        {
            var selection = SelectionFor(snapshot.Request.Id, questionIndex);
            if (!selection.Add(optionIndex)) selection.Remove(optionIndex);

            controller.Refresh(Build(snapshot, selectedSessionId));
            EnsureExpanded(ActivityIdFor(selectedSessionId));
            return;
        }

        RecordAnswer(snapshot.Request, question, question.Options[optionIndex].Label);
        AdvanceQuestion(snapshot, questionIndex);
    }

    /// <summary>Mengirim pilihan multi-select untuk pertanyaan yang sedang tampil.</summary>
    public void SubmitAnswer()
    {
        if (selectedSessionId is null || !sessions.TryGetValue(selectedSessionId, out var snapshot)) return;
        if (snapshot.Request?.Questions is not { Count: > 0 } questions) return;

        var questionIndex = Math.Clamp(questionIndexes.GetValueOrDefault(snapshot.Request.Id), 0, questions.Count - 1);
        var question = questions[questionIndex];
        var selection = SelectionFor(snapshot.Request.Id, questionIndex);
        if (selection.Count == 0) return;

        var labels = question.Options
            .Where((_, index) => selection.Contains(index))
            .Select(option => option.Label);
        RecordAnswer(snapshot.Request, question, string.Join(", ", labels));
        multiSelections.Remove(SelectionKey(snapshot.Request.Id, questionIndex));
        AdvanceQuestion(snapshot, questionIndex);
    }

    /// <summary>Memilih sesi yang ditampilkan sebagai kartu utama.</summary>
    public void Select(string sessionId)
    {
        if (!sessions.ContainsKey(sessionId)) return;

        selectedSessionId = sessionId;
        Poll();
        EnsureExpanded(ActivityIdFor(sessionId));
    }

    /// <summary>Membuka diff penuh dari langkah terakhir yang mengubah berkas.</summary>
    public void OpenDiff()
    {
        if (selectedSessionId is null || !sessions.TryGetValue(selectedSessionId, out var snapshot)) return;
        var step = LatestStepWithDiff(snapshot.Steps);
        if (step is null || string.IsNullOrWhiteSpace(step.Diff)) return;

        var name = string.IsNullOrWhiteSpace(step.Path) ? snapshot.Tool : Path.GetFileName(step.Path);
        DiffRequested?.Invoke($"{snapshot.Tool} · {name}", step.Diff);
    }

    /// <summary>Membuka terminal di folder kerja sesi yang dipilih.</summary>
    public bool OpenTerminal()
    {
        if (selectedSessionId is null || !sessions.TryGetValue(selectedSessionId, out var snapshot)) return false;
        return OpenTerminalAt(snapshot.Cwd);
    }

    /// <summary>
    /// Menyerahkan permintaan yang menunggu kembali ke terminal, lalu membuka
    /// terminal di folder sesi. Hook langsung keluar tanpa keputusan.
    /// </summary>
    public void FallbackToTerminal()
    {
        if (selectedSessionId is null || !sessions.TryGetValue(selectedSessionId, out var snapshot))
        {
            OpenTerminal();
            return;
        }

        var cwd = snapshot.Cwd;
        if (snapshot.Request is not { } request)
        {
            OpenTerminalAt(cwd);
            return;
        }

        if (!AgentSessionStore.Respond(directory, request.Id, approved: false, fallback: true))
        {
            Log.Write($"agen: fallback {request.Id} gagal ditulis");
            return;
        }

        Log.Write($"agen: {selectedSessionId} permintaan {request.Id} diteruskan ke terminal");
        ClearRequest(selectedSessionId, request.Id);
        Poll();
    }

    private static bool OpenTerminalAt(string? cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd)) return false;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "wt.exe",
                Arguments = $"-d \"{cwd}\"",
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception first)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/k cd /d \"{cwd}\"",
                    UseShellExecute = true,
                });
                return true;
            }
            catch (Exception second)
            {
                Log.Write($"agen: terminal gagal dibuka ({first.Message}; {second.Message})");
                return false;
            }
        }
    }

    private void ClearRequest(string sessionId, string requestId)
    {
        answeredRequests.Add(requestId);
        questionIndexes.Remove(requestId);
        answers.Remove(requestId);
        foreach (var key in multiSelections.Keys.Where(key => key.StartsWith(requestId + ":", StringComparison.Ordinal)).ToList())
        {
            multiSelections.Remove(key);
        }

        controller.Remove(ActivityIdFor(sessionId));
        sessions.Remove(sessionId);
        selectedSessionId = null;
    }

    public void Dispose()
    {
        timer.Stop();
        if (watcher is not null)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
            watcher = null;
        }

        RemoveAll();
        GC.SuppressFinalize(this);
    }

    private void InitWatcher()
    {
        try
        {
            if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);

            watcher = new FileSystemWatcher(directory, "*.json")
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };

            watcher.Changed += (_, _) => _ = dispatcher.BeginInvoke(Poll);
            watcher.Created += (_, _) => _ = dispatcher.BeginInvoke(Poll);
            watcher.Deleted += (_, _) => _ = dispatcher.BeginInvoke(Poll);
            watcher.Renamed += (_, _) => _ = dispatcher.BeginInvoke(Poll);
        }
        catch (Exception ex)
        {
            Log.Write($"agen: watcher gagal dimulai ({ex.Message})");
        }
    }

    public void Poll()
    {
        if (!Enabled)
        {
            RemoveAll();
            return;
        }

        var all = AgentSessionStore.ReadAll(directory).ToList();

        // Tetap dukung berkas tunggal lama (event palsu dan alat agen lain).
        var legacy = AgentStatusFile.Read();
        if (legacy is not null) all.Add(legacy with { SessionId = legacy.SessionId ?? "legacy" });

        var now = DateTimeOffset.Now;
        PruneFinished(now);
        TrackActivity(all, now);

        // Fokuskan sesi hanya saat permintaan baru muncul, bukan setiap poll;
        // pilihan manual pengguna lewat chip tidak boleh direbut kembali.
        var activeRequests = all
            .Where(snapshot => snapshot.Request is not null)
            .Select(snapshot => snapshot.Request!.Id)
            .ToHashSet(StringComparer.Ordinal);
        seenRequests.RemoveWhere(id => !activeRequests.Contains(id));

        var freshRequest = all
            .Where(snapshot => snapshot.Request is not null && !seenRequests.Contains(snapshot.Request.Id))
            .OrderByDescending(snapshot => snapshot.UpdatedAt)
            .FirstOrDefault();
        if (freshRequest is not null)
        {
            selectedSessionId = AgentSessionStore.SafeName(freshRequest.SessionId);
            foreach (var id in activeRequests) seenRequests.Add(id);
        }

        var loaded = all
            .Where(snapshot => !IsFinishedState(snapshot.State))
            .Where(snapshot => snapshot.State is not "idle" || snapshot.Request is not null)
            .Where(snapshot => snapshot.Request is null || !answeredRequests.Contains(snapshot.Request.Id))
            .ToList();

        if (loaded.Count == 0)
        {
            ClearActive();
            return;
        }

        var byId = loaded
            .GroupBy(snapshot => AgentSessionStore.SafeName(snapshot.SessionId), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal);

        foreach (var stale in sessions.Keys.Where(id => !byId.ContainsKey(id)).ToList())
        {
            controller.Remove(ActivityIdFor(stale));
            sessions.Remove(stale);
            activeSessions.Remove(stale);
            startedAt.Remove(stale);
        }

        if (selectedSessionId is null || !byId.ContainsKey(selectedSessionId))
        {
            selectedSessionId = byId.Values
                .Where(snapshot => snapshot.Request is not null)
                .OrderByDescending(snapshot => snapshot.UpdatedAt)
                .Select(snapshot => AgentSessionStore.SafeName(snapshot.SessionId))
                .FirstOrDefault() ?? byId.Keys.FirstOrDefault();
        }

        foreach (var (id, snapshot) in byId)
        {
            sessions[id] = snapshot;
            controller.Refresh(Build(snapshot, id));
        }

        if (selectedSessionId is not null
            && byId.TryGetValue(selectedSessionId, out var current)
            && current.Request is not null)
        {
            EnsureExpanded(ActivityIdFor(selectedSessionId));
        }

        PublishSessions(byId);
    }

    private void TrackActivity(IEnumerable<AgentSnapshot> all, DateTimeOffset now)
    {
        foreach (var snapshot in all)
        {
            var id = AgentSessionStore.SafeName(snapshot.SessionId);

            if (IsFinishedState(snapshot.State))
            {
                if (finished.ContainsKey(id)) continue;

                var wasActive = activeSessions.Remove(id);
                var hadStart = startedAt.Remove(id, out var start);
                DeleteStatus(snapshot);
                if (!wasActive) continue;

                var duration = hadStart && now > start ? now - start : TimeSpan.Zero;
                var activity = BuildFinished(snapshot, id, duration);
                finished[id] = new FinishedActivity(activity, now.AddSeconds(8));
                controller.Refresh(activity);
                continue;
            }

            if (snapshot.Request is null && snapshot.State is "idle")
            {
                activeSessions.Remove(id);
                startedAt.Remove(id);
                continue;
            }

            if (activeSessions.Add(id))
            {
                startedAt[id] = now;
                if (finished.Remove(id, out var previous))
                {
                    controller.Remove(previous.Activity.Id);
                }
            }
        }
    }

    private void PruneFinished(DateTimeOffset now)
    {
        foreach (var (id, item) in finished.ToList())
        {
            if (item.Until > now) continue;

            controller.Remove(item.Activity.Id);
            finished.Remove(id);
        }
    }

    private void DeleteStatus(AgentSnapshot snapshot)
    {
        if (snapshot.SessionId is not { Length: > 0 } sessionId) return;
        if (sessionId.Equals("legacy", StringComparison.OrdinalIgnoreCase)) return;

        try
        {
            File.Delete(AgentSessionStore.StatusPathFor(directory, sessionId));
        }
        catch (Exception error)
        {
            Log.Write($"agen: berkas selesai {sessionId} tidak bisa dihapus ({error.Message})");
        }
    }

    private static bool IsFinishedState(string? state) =>
        state is "done" or "finished" or "ended" or "complete" or "completed";

    private void ClearActive()
    {
        foreach (var id in sessions.Keys.ToList())
        {
            controller.Remove(ActivityIdFor(id));
            activeSessions.Remove(id);
            startedAt.Remove(id);
        }

        sessions.Clear();
        selectedSessionId = null;
        if (Sessions.Count == 0) return;

        Sessions = Array.Empty<AgentSessionChip>();
        SessionsChanged?.Invoke(Sessions);
    }

    private void RemoveFinished()
    {
        foreach (var item in finished.Values)
        {
            controller.Remove(item.Activity.Id);
        }

        finished.Clear();
    }

    private void RemoveAll()
    {
        if (sessions.Count == 0 && Sessions.Count == 0 && finished.Count == 0) return;

        ClearActive();
        activeSessions.Clear();
        startedAt.Clear();
        RemoveFinished();
    }

    /// <summary>Membuka kartu agen sampai expanded tanpa melompati state machine.</summary>
    private void EnsureExpanded(string activityId)
    {
        for (var step = 0; step < 2; step++)
        {
            var primary = controller.Presentation.Primary;
            if (primary?.Id != activityId || primary.State == ActivityState.Expanded) return;

            controller.TapPrimary();
        }
    }

    private void PublishSessions(IReadOnlyDictionary<string, AgentSnapshot> byId)
    {
        var chips = byId
            .OrderByDescending(pair => pair.Value.Request is not null)
            .ThenByDescending(pair => pair.Key == selectedSessionId)
            .ThenByDescending(pair => pair.Value.UpdatedAt)
            .Select(pair => new AgentSessionChip(
                pair.Key,
                LabelFor(pair.Value),
                StateText(pair.Value),
                pair.Value.Request is not null,
                pair.Key == selectedSessionId))
            .ToList();

        if (chips.SequenceEqual(Sessions))
        {
            Sessions = chips;
            return;
        }

        Sessions = chips;
        SessionsChanged?.Invoke(chips);
    }

    private static string LabelFor(AgentSnapshot snapshot)
    {
        var cwd = snapshot.Cwd?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var project = string.IsNullOrWhiteSpace(cwd) ? null : Path.GetFileName(cwd);
        if (string.IsNullOrWhiteSpace(project)) return snapshot.Tool;

        return snapshot.Tool.Equals("Claude Code", StringComparison.OrdinalIgnoreCase)
            ? project
            : $"{snapshot.Tool} · {project}";
    }

    private string StateText(AgentSnapshot snapshot)
    {
        if (snapshot.Request?.Questions is { Count: > 0 }) return text.Get("agent.question");

        return snapshot.State switch
        {
            "waiting" or "permission" => text.Get("agent.waiting"),
            "working" or "running" => text.Get("agent.working"),
            "done" or "finished" or "ended" or "complete" or "completed" => text.Get("agent.done"),
            "error" or "failed" => text.Get("agent.error"),
            _ => text.Get("agent.idle"),
        };
    }

    private HashSet<int> SelectionFor(string requestId, int questionIndex)
    {
        var key = SelectionKey(requestId, questionIndex);
        if (!multiSelections.TryGetValue(key, out var selection))
        {
            selection = new HashSet<int>();
            multiSelections[key] = selection;
        }

        return selection;
    }

    private static string SelectionKey(string requestId, int questionIndex) => $"{requestId}:{questionIndex}";

    private void RecordAnswer(AgentRequest request, AgentQuestion question, string label)
    {
        if (!answers.TryGetValue(request.Id, out var selected))
        {
            selected = new Dictionary<string, string>(StringComparer.Ordinal);
            answers[request.Id] = selected;
        }

        selected[question.Question] = label;
    }

    private void AdvanceQuestion(AgentSnapshot snapshot, int questionIndex)
    {
        var request = snapshot.Request!;
        if (questionIndex + 1 < request.Questions!.Count)
        {
            questionIndexes[request.Id] = questionIndex + 1;
            controller.Refresh(Build(snapshot, selectedSessionId!));
            EnsureExpanded(ActivityIdFor(selectedSessionId));
            return;
        }

        Respond(true, answers: answers.GetValueOrDefault(request.Id));
    }

    private Activity Build(AgentSnapshot snapshot, string sessionId)
    {
        var request = snapshot.Request;
        var questions = request?.Questions;
        var hasQuestion = questions is { Count: > 0 };
        var questionIndex = hasQuestion
            ? Math.Clamp(questionIndexes.GetValueOrDefault(request!.Id), 0, questions!.Count - 1)
            : 0;
        var actions = new List<ActivityAction>();

        if (hasQuestion)
        {
            var question = questions![questionIndex];
            var selection = question.MultiSelect ? SelectionFor(request!.Id, questionIndex) : null;
            for (var i = 0; i < question.Options.Count; i++)
            {
                var label = question.Options[i].Label;
                if (selection is not null)
                {
                    label = (selection.Contains(i) ? "\u2713 " : "\u2610 ") + label;
                }

                actions.Add(new ActivityAction($"agent.answer:{questionIndex}:{i}", label, "app"));
            }

            if (selection is { Count: > 0 })
            {
                actions.Add(new ActivityAction("agent.submit", text.Get("agent.submit"), "check"));
            }

            actions.Add(new ActivityAction("agent.question.cancel", text.Get("agent.reject"), "close"));
        }
        else if (request is not null)
        {
            actions.Add(new ActivityAction("agent.reject", text.Get("agent.reject"), "close"));
            actions.Add(new ActivityAction("agent.approve", text.Get("agent.approve"), "check"));
            if (request.CanAlways)
            {
                actions.Add(new ActivityAction("agent.always", text.Get("agent.always"), "check"));
            }
        }

        if (!hasQuestion && LatestStepWithDiff(snapshot.Steps) is not null)
        {
            actions.Add(new ActivityAction("agent.diff", text.Get("agent.diff"), "file"));
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Cwd))
        {
            actions.Add(new ActivityAction(
                request is not null ? "agent.fallback" : "agent.terminal",
                text.Get("agent.terminal"),
                "app"));
        }

        var state = hasQuestion
            ? text.Format("agent.questionProgress", questionIndex + 1, questions!.Count)
            : StateText(snapshot);

        var subtitle = request is null && snapshot.Used is { } used && snapshot.Limit is { } limit
            ? text.Format("agent.usage", used, limit)
            : state;

        string? caption;
        if (hasQuestion)
        {
            caption = questions![questionIndex].Question;
        }
        else if (request is not null)
        {
            caption = string.IsNullOrWhiteSpace(request.Detail) ? request.Summary : request.Detail;
        }
        else
        {
            caption = LatestStep(snapshot.Steps);
        }

        return new Activity(
            id: ActivityIdFor(sessionId),
            kind: ActivityKind.Agent,
            priority: request is not null
                ? sessionId == selectedSessionId ? 100 : 95
                : sessionId == selectedSessionId ? 96 : 93,
            title: snapshot.Tool,
            subtitle: subtitle,
            actions: actions,
            caption: caption,
            isLive: true,
            isCritical: request is not null,
            pinned: request is not null,
            state: request is not null ? ActivityState.Expanded : ActivityState.Compact);
    }

    private Activity BuildFinished(AgentSnapshot snapshot, string sessionId, TimeSpan duration)
    {
        var caption = duration.TotalSeconds >= 1
            ? text.Format("agent.doneDetail", FormatDuration(duration))
            : text.Get("agent.done");

        return new Activity(
            id: DoneActivityIdFor(sessionId),
            kind: ActivityKind.Agent,
            priority: 90,
            title: snapshot.Tool,
            subtitle: LabelFor(snapshot),
            caption: caption,
            isLive: false,
            isCritical: false,
            pinned: false,
            state: ActivityState.Expanded);
    }

    private static string DoneActivityIdFor(string sessionId) => ActivityIdPrefix + "done:" + sessionId;

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalMinutes >= 1) return $"{(int)duration.TotalMinutes}m {duration.Seconds}s";
        return $"{Math.Max(1, (int)duration.TotalSeconds)}s";
    }

    private static AgentStep? LatestStepWithDiff(IReadOnlyList<AgentStep>? steps) =>
        steps?.LastOrDefault(step => !string.IsNullOrWhiteSpace(step.Diff));

    private static string? LatestStep(IReadOnlyList<AgentStep>? steps)
    {
        if (steps is not { Count: > 0 }) return null;

        var step = steps[^1];
        var diff = step.Added > 0 || step.Removed > 0 ? $"  +{step.Added} −{step.Removed}" : string.Empty;
        return step.Summary + diff;
    }
}
