using System.Collections.ObjectModel;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Core;

namespace DynamicIsland.App;

/// <summary>
/// Asisten AI opsional (Tahap 5c.17). Kunci hanya ada di memori jendela ini,
/// tidak ditulis ke settings.json, dan tidak ada data yang dikirim sebelum
/// pengguna menekan Kirim.
/// </summary>
public partial class AssistantWindow : Window
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(45) };

    private readonly IslandText text;
    private readonly bool rememberChat;
    private readonly ObservableCollection<ChatBubble> bubbles = new();
    private readonly List<AssistantMessage> conversation = new();
    private CancellationTokenSource? sending;
    private bool initializing;

    public AssistantWindow(IslandText text, string? endpoint, string? model, bool rememberChat = false)
    {
        this.text = text;
        this.rememberChat = rememberChat;
        InitializeComponent();

        Title = text.Get("assistant.title");
        PrivacyText.Text = text.Get("assistant.privacy");
        ProviderLabel.Text = text.Get("assistant.provider");
        EndpointLabel.Text = text.Get("assistant.endpoint");
        ModelLabel.Text = text.Get("assistant.model");
        QuestionLabel.Text = text.Get("assistant.question");
        SendButton.Content = text.Get("assistant.send");
        StopButton.Content = text.Get("assistant.stop");
        NewChatButton.Content = text.Get("assistant.newChat");
        ChatEmpty.Text = text.Get("assistant.empty");
        ChatList.ItemsSource = bubbles;

        var provider = AssistantProviders.MatchEndpoint(endpoint) ?? AssistantProviders.Default;
        ProviderBox.ItemsSource = AssistantProviders.All;
        ProviderBox.DisplayMemberPath = nameof(AssistantProvider.Name);

        initializing = true;
        ProviderBox.SelectedItem = provider;
        EndpointBox.Text = string.IsNullOrWhiteSpace(endpoint) ? provider.Endpoint : endpoint;
        ModelBox.Text = string.IsNullOrWhiteSpace(model) ? provider.DefaultModel : model;
        initializing = false;

        UpdateKeyLabel(provider);
        if (rememberChat) Restore();

        Closed += (_, _) =>
        {
            sending?.Cancel();
            Persist();
        };
        Loaded += (_, _) =>
        {
            QuestionBox.Focus();
            if (bubbles.Count > 0) ChatScroll.ScrollToEnd();
        };
    }

    private void Restore()
    {
        var stored = AssistantChatStore.Load();
        if (stored.Count == 0) return;

        conversation.AddRange(stored);
        foreach (var message in stored)
        {
            var isUser = string.Equals(message.Role, "user", StringComparison.OrdinalIgnoreCase);
            bubbles.Add(new ChatBubble(
                isUser ? text.Get("assistant.you") : text.Get("assistant.name"),
                message.Content,
                isUser));
        }

        ChatEmpty.Visibility = Visibility.Collapsed;
    }

    private void Persist()
    {
        if (!rememberChat) return;

        if (conversation.Count == 0) AssistantChatStore.Clear();
        else AssistantChatStore.Save(conversation);
    }

    private void Provider_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (initializing || ProviderBox.SelectedItem is not AssistantProvider provider) return;

        EndpointBox.Text = provider.Endpoint;
        ModelBox.Text = provider.DefaultModel;
        UpdateKeyLabel(provider);
    }

    private void UpdateKeyLabel(AssistantProvider provider) =>
        KeyLabel.Text = text.Get(provider.RequiresKey ? "assistant.key" : "assistant.keyOptional");

    public string Endpoint => EndpointBox.Text.Trim();

    public string Model => ModelBox.Text.Trim();

    private void QuestionBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || (Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;

        e.Handled = true;
        Send_Click(this, new RoutedEventArgs());
    }

    private void NewChat_Click(object sender, RoutedEventArgs e)
    {
        if (sending is not null) return;

        conversation.Clear();
        bubbles.Clear();
        AssistantChatStore.Clear();
        ChatEmpty.Visibility = Visibility.Visible;
        ChatScroll.ScrollToTop();
        StatusText.Text = string.Empty;
        QuestionBox.Clear();
        QuestionBox.Focus();
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => sending?.Cancel();

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (sending is not null) return;

        var question = QuestionBox.Text.Trim();
        var endpoint = EndpointBox.Text.Trim();
        var key = KeyBox.Password;
        var provider = ProviderBox.SelectedItem as AssistantProvider ?? AssistantProviders.Default;

        if (question.Length == 0)
        {
            StatusText.Text = text.Get("assistant.needQuestion");
            return;
        }

        if (!AssistantRules.ValidEndpoint(endpoint))
        {
            StatusText.Text = text.Get("assistant.badEndpoint");
            return;
        }

        if (provider.RequiresKey && key.Length == 0)
        {
            StatusText.Text = text.Get("assistant.needKey");
            return;
        }

        SendButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        NewChatButton.IsEnabled = false;
        StatusText.Text = text.Get("assistant.sending");
        AddBubble(text.Get("assistant.you"), question, isUser: true);
        conversation.Add(new AssistantMessage("user", question));
        Persist();
        QuestionBox.Clear();

        var cancellation = new CancellationTokenSource();
        sending = cancellation;

        try
        {
            var spec = AssistantRules.BuildRequest(provider, conversation, Model, key);
            using var request = new HttpRequestMessage(HttpMethod.Post, spec.Url);
            foreach (var (name, value) in spec.Headers)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }

            request.Content = new StringContent(spec.Body, Encoding.UTF8, "application/json");

            using var response = await Client.SendAsync(request, cancellation.Token);
            var body = await response.Content.ReadAsStringAsync(cancellation.Token);

            if (!response.IsSuccessStatusCode)
            {
                StatusText.Text = text.Format("assistant.failed", (int)response.StatusCode);
                Log.Write($"asisten: HTTP {(int)response.StatusCode}");
                return;
            }

            var answer = AssistantRules.ReadAnswer(provider.Protocol, body);
            if (string.IsNullOrWhiteSpace(answer))
            {
                StatusText.Text = text.Get("assistant.noAnswer");
                return;
            }

            conversation.Add(new AssistantMessage("assistant", answer));
            AddBubble(provider.Name, answer, isUser: false);
            Persist();
            StatusText.Text = string.Empty;
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = text.Get(cancellation.IsCancellationRequested ? "assistant.stopped" : "assistant.offline");
        }
        catch (JsonException)
        {
            StatusText.Text = text.Get("assistant.noAnswer");
            Log.Write("asisten: jawaban bukan JSON yang dikenal");
        }
        catch (HttpRequestException error)
        {
            StatusText.Text = text.Get("assistant.offline");
            var safe = key.Length > 0 ? error.Message.Replace(key, "***") : error.Message;
            Log.Write("asisten: " + safe);
        }
        finally
        {
            if (ReferenceEquals(sending, cancellation)) sending = null;
            cancellation.Dispose();
            SendButton.IsEnabled = true;
            StopButton.IsEnabled = false;
            NewChatButton.IsEnabled = true;
            QuestionBox.Focus();
        }
    }

    private void AddBubble(string role, string message, bool isUser)
    {
        bubbles.Add(new ChatBubble(role, message, isUser));
        ChatEmpty.Visibility = Visibility.Collapsed;
        _ = Dispatcher.BeginInvoke(ChatScroll.ScrollToEnd, DispatcherPriority.Background);
    }
}

/// <summary>Satu gelembung percakapan di jendela asisten.</summary>
public sealed class ChatBubble
{
    private static readonly SolidColorBrush UserBackground = MakeBrush(0x9F, 0x43, 0x2A);
    private static readonly SolidColorBrush AssistantBackground = MakeBrush(0x2A, 0x2A, 0x2C);
    private static readonly SolidColorBrush AssistantText = MakeBrush(0xF2, 0xF2, 0xF2);

    public ChatBubble(string role, string message, bool isUser)
    {
        Role = role;
        Text = message;
        IsUser = isUser;
    }

    public string Role { get; }

    public string Text { get; }

    public bool IsUser { get; }

    public Brush BubbleBrush => IsUser ? UserBackground : AssistantBackground;

    public Brush TextBrush => IsUser ? Brushes.White : AssistantText;

    public HorizontalAlignment Alignment => IsUser ? HorizontalAlignment.Right : HorizontalAlignment.Left;

    private static SolidColorBrush MakeBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
