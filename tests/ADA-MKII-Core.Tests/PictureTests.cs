using System.Runtime.CompilerServices;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pc;
using ADA_MKII_Core.Pictures;
using ADA_MKII_Core.Pipeline;
using ADA_MKII_Core.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace ADA_MKII_Core.Tests;

/// <summary>Whole turns with a picture in them, and what the model is then able to do.</summary>
public sealed class PictureTests
{
    private static readonly Picture Photo = new([0xFF, 0xD8, 0xFF, 1, 2, 3]);

    private readonly Me _me = new();
    private readonly Preferences _settings = new() { [SettingKeys.PcControlEnabled] = "true" };
    private readonly Conversations _conversations = new();
    private readonly ScriptedModel _model = new();
    private readonly PcHub _hub = new(TimeProvider.System);
    private readonly RecentPictures _recent = new(TimeProvider.System);
    private readonly SpyTool _delete = new("delete_note");
    private readonly SpyTool _unknown = new("added_later");
    private readonly SpyTool _create = new("create_note");

    [Fact]
    public async Task Sends_the_picture_but_stores_only_that_there_was_one()
    {
        await Ask("What plant is this?", Photo);

        _model.Requests.Single().Messages[^1].Picture.ShouldBe(Photo);
        _conversations.All.Single().Messages[0].Content.ShouldBe("What plant is this?\n(A picture was attached.)");
    }

    [Fact]
    public async Task A_picture_needs_no_words()
    {
        await Ask(" ", Photo);

        _model.Requests.Single().Messages[^1].Content.ShouldBe("What is this?");
    }

    [Fact]
    public async Task Refuses_something_that_is_not_a_picture()
    {
        (await Ask("Look", new Picture([1, 2, 3, 4]))).Last().Type.ShouldBe(ChatStreamEvent.ErrorType);
        (await Ask("Look", new Picture(null!))).Last().Type.ShouldBe(ChatStreamEvent.ErrorType);
        _model.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Writing_in_a_photo_cannot_delete_or_reach_the_pc()
    {
        ConnectPc(PcAccess.Allow);

        // A model that does as the picture says, tools it was not offered included.
        _model.Calls("delete_note", "pc_open_app", "pc_look_at_screen", "added_later", "create_note");
        await Ask("What does this say?", Photo);

        Offered(0).ShouldBe(["create_note"]);
        _delete.Uses.ShouldBe(0);
        _unknown.Uses.ShouldBe(0);
        _create.Uses.ShouldBe(1);
        _model.Requests[1].Messages.Count(m => m.Content == PictureRules.Refusal).ShouldBe(4);
        _hub.Find(_me.AccountId)!.Commands.TryRead(out _).ShouldBeFalse();
    }

    [Fact]
    public async Task The_screen_is_seen_and_then_the_same_limits_apply()
    {
        ConnectPc(PcAccess.Allow);
        _model.Calls("pc_look_at_screen", "create_note");
        _model.Calls("pc_open_app", "delete_note");

        var turn = Ask("What is this error?", null);
        await AnswerPc(PcResult.Success("ok") with { Picture = Photo });
        await turn;

        // Results follow their calls directly, and the picture comes after them all.
        var sent = _model.Requests[1].Messages;
        sent.TakeLast(3).Select(m => m.Role).ShouldBe([ChatRole.Tool, ChatRole.Tool, ChatRole.User]);
        sent[^1].Picture.ShouldBe(Photo);

        Offered(0).ShouldContain("delete_note");
        Offered(1).ShouldBe(["create_note"]);
        _create.Uses.ShouldBe(1);
        _delete.Uses.ShouldBe(0);
        _hub.Find(_me.AccountId)!.Commands.TryRead(out _).ShouldBeFalse();
    }

    [Fact]
    public async Task The_next_message_has_every_tool_again_and_can_look_back()
    {
        await Ask("What plant is this?", Photo);
        var conversation = _conversations.All.Single().Id;

        _model.Calls("look_again");
        await Ask("And the one behind it?", null, conversation);

        Offered(1).ShouldContain("delete_note");
        Offered(1).ShouldContain("look_again");
        _model.Requests[1].Messages.ShouldAllBe(m => m.Picture == null);
        _model.Requests[2].Messages[^1].Picture.ShouldBe(Photo);

        // Another conversation, or another person, has nothing to look back at.
        await Ask("Hello", null);
        Offered(3).ShouldNotContain("look_again");
        _recent.Find(Guid.NewGuid(), conversation).ShouldBeNull();
    }

    [Fact]
    public void Pictures_are_forgotten_after_a_while()
    {
        var clock = new ManualTimer();
        var recent = new RecentPictures(clock);
        var conversation = Guid.NewGuid();

        recent.Keep(_me.AccountId, conversation, Photo);
        var first = clock.Elapse;
        recent.Keep(_me.AccountId, conversation, Photo);

        // The first one's time running out must not take its replacement with it.
        first!();
        recent.Find(_me.AccountId, conversation).ShouldNotBeNull();
        clock.Elapse!();
        recent.Find(_me.AccountId, conversation).ShouldBeNull();
    }

    [Fact]
    public async Task Looking_at_the_screen_is_off_unless_the_pc_allows_it()
    {
        ConnectPc(null);
        (await Pc.RequestAsync(PcActions.LookAtScreen, PcScreenAreas.Window, CancellationToken.None)).Ok.ShouldBeFalse();
        _hub.Find(_me.AccountId)!.Commands.TryRead(out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Asking_first_gives_the_picture_to_the_user_and_not_the_model()
    {
        ConnectPc(PcAccess.Ask);

        var asked = await Pc.RequestAsync(PcActions.LookAtScreen, PcScreenAreas.Window, CancellationToken.None);
        asked.Message.ShouldStartWith("NOT DONE YET");
        asked.Picture.ShouldBeNull();

        var approval = (await Pc.ListApprovalsAsync(CancellationToken.None)).Single();
        var decision = Pc.DecideAsync(approval.Id, true, CancellationToken.None);
        await AnswerPc(PcResult.Success("ok") with { Picture = Photo });

        (await decision).Picture.ShouldBe(Photo);
    }

    [Fact]
    public async Task Only_looking_can_bring_back_a_picture()
    {
        ConnectPc(PcAccess.Allow);

        var opened = Pc.RequestAsync(PcActions.OpenApp, "Notepad", CancellationToken.None);
        await AnswerPc(PcResult.Success("Opened.") with { Picture = Photo });
        (await opened).Picture.ShouldBeNull();

        var looked = Pc.RequestAsync(PcActions.LookAtScreen, PcScreenAreas.Screen, CancellationToken.None);
        await AnswerPc(PcResult.Success("ok") with { Picture = new Picture([1, 2, 3, 4]) });
        (await looked).Ok.ShouldBeFalse();
    }

    private PcControlService Pc => new(_hub, _settings, _me);

    private void ConnectPc(PcAccess? look)
    {
        var permissions = new Dictionary<string, PcAccess> { [PcActions.OpenApp] = PcAccess.Allow };

        if (look is { } access)
        {
            permissions[PcActions.LookAtScreen] = access;
        }

        _hub.Connect(_me.AccountId, new PcHello(Guid.NewGuid(), "DESK", permissions, ["Notepad"]));
    }

    /// <summary>Plays the companion for one command.</summary>
    private async Task AnswerPc(PcResult result)
    {
        var pc = _hub.Find(_me.AccountId)!;
        var command = await pc.Commands.ReadAsync(CancellationToken.None);
        pc.Claim(command.Id).ShouldBeTrue();
        pc.Complete(command.Id, result).ShouldBeTrue();
    }

    private List<string> Offered(int request) => [.. _model.Requests[request].Tools.Select(t => t.Name)];

    private async Task<List<ChatStreamEvent>> Ask(string message, Picture? picture, Guid? conversation = null)
    {
        var turn = new AssistantTurnContext(TimeProvider.System);
        IAssistantTool[] tools =
            [_delete, _unknown, _create, new PcOpenAppTool(Pc), new PcLookTool(Pc), new LookAgainTool(_recent, _me, turn)];

        var pipeline = new AssistantPipeline(
            _model, new NoCatalog(), _conversations, _settings, new NoUsage(),
            new ToolRegistry(tools, NullLogger<ToolRegistry>.Instance), new NoCatalog(), new NoMemories(), [], turn, _recent, _me,
            Options.Create(new AssistantOptions()), TimeProvider.System, NullLogger<AssistantPipeline>.Instance);

        var events = new List<ChatStreamEvent>();

        await foreach (var evt in pipeline.RunAsync(new ChatRequest(conversation, message) { Picture = picture }, CancellationToken.None))
        {
            events.Add(evt);
        }

        return events;
    }

    private sealed class ScriptedModel : ILlmProvider
    {
        private readonly Queue<string[]> _calls = new();

        public List<LlmRequest> Requests { get; } = [];

        public string Name => "scripted";

        /// <summary>Asks for these tools on its next reply, instead of answering.</summary>
        public void Calls(params string[] tools) => _calls.Enqueue(tools);

        public async IAsyncEnumerable<LlmDelta> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            // The pipeline goes on adding to its list, so keep it as it was.
            Requests.Add(request with { Messages = [.. request.Messages] });
            await Task.Yield();

            yield return _calls.TryDequeue(out var tools)
                ? new LlmDelta(null, ToolCalls: [.. tools.Select(t => new LlmToolCall(Guid.NewGuid().ToString(), t, """{"app":"Notepad"}"""))])
                : new LlmDelta("Done.");
        }
    }

    private sealed class SpyTool(string name) : IAssistantTool
    {
        public int Uses { get; private set; }

        public string Name => name;

        public string Description => name;

        public string JsonSchema => "{}";

        public Task<ToolResult> InvokeAsync(System.Text.Json.JsonElement arguments, CancellationToken cancellationToken)
        {
            Uses++;
            return Task.FromResult(ToolResult.Success("ok"));
        }
    }

    private sealed class ManualTimer : TimeProvider, ITimer
    {
        public Action? Elapse { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Elapse = () => callback(state);
            return this;
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Me : IAccountContext
    {
        public Guid AccountId { get; } = Guid.NewGuid();

        public bool IsAuthenticated => true;
    }

    private sealed class Preferences : Dictionary<string, string>, ISettingsStore
    {
        public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken) =>
            Task.FromResult(TryGetValue(key, out var value) ? (T?)(object)value : default);

        public Task SetAsync<T>(string key, T value, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<SettingDto>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Conversations : IConversationStore
    {
        public List<ConversationDto> All { get; } = [];

        public Task<ConversationDto> CreateAsync(string? title, CancellationToken cancellationToken)
        {
            All.Add(new ConversationDto(Guid.NewGuid(), title!, default, default, []));
            return Task.FromResult(All[^1]);
        }

        public Task<ConversationDto?> GetAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(All.Find(c => c.Id == id));

        public Task<ChatMessageDto?> AppendMessageAsync(Guid conversationId, AppendMessageRequest request, CancellationToken cancellationToken)
        {
            var index = All.FindIndex(c => c.Id == conversationId);
            var message = new ChatMessageDto(Guid.NewGuid(), conversationId, request.Role, request.Content, default, 0, 0);
            All[index] = All[index] with { Messages = [.. All[index].Messages, message] };
            return Task.FromResult<ChatMessageDto?>(message);
        }

        public Task<IReadOnlyList<ConversationDto>> ListAsync(int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class NoCatalog : ILlmProviderCatalog, IWebSearchCatalog
    {
        Task<IReadOnlyList<string>> IWebSearchCatalog.ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<LlmProviderDto>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LlmProviderDto>>([]);
    }

    private sealed class NoUsage : IUsageStore
    {
        public Task<long> GetTokensSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) => Task.FromResult(0L);
    }

    private sealed class NoMemories : IMemoryStore
    {
        public Task<IReadOnlyList<MemoryDto>> ListRecentAsync(int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MemoryDto>>([]);

        public Task<MemoryDto> CreateAsync(CreateMemoryRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<MemoryDto>> SearchAsync(string query, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
