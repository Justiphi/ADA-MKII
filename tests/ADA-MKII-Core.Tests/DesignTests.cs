using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pipeline;
using ADA_MKII_Core.Tools;
using ADA_MKII_Core.Workshop;
using Shouldly;
using Xunit;

namespace ADA_MKII_Core.Tests;

public sealed class DesignTests
{
    private readonly ShedStore _store = new();
    private readonly DesignHub _hub = new(TimeProvider.System);
    private readonly Owner _owner = new();
    private readonly DesignWorkshop _workshop;

    public DesignTests() => _workshop = new DesignWorkshop(_store, _hub, _owner, TimeProvider.System);

    private const string Table =
        """
        {"new_model":"Table","add":[
          {"name":"top","shape":"box","width":1200,"depth":600,"height":30,"at":[0,0,735],"colour":"saddle brown"},
          {"name":"leg","shape":"cylinder","diameter":50,"height":720,"at":[550,250,360],"mirror":"xy","group":"legs"}]}
        """;

    [Fact]
    public async Task Builds_a_table_and_says_where_everything_went()
    {
        var result = await Build(Table);

        result.Ok.ShouldBeTrue();
        result.Content.ShouldContain("2 parts, 1200 wide, 600 deep and 750 high");
        result.Content.ShouldContain("leg: x -575 to 575, y -275 to 275, z 0 to 720");
        result.Content.ShouldNotContain("Touching nothing");
        _store.Last.Parts[0].Colour.ShouldBe("#8b4513");
        PartGeometry.Placements(_store.Last.Parts[1]).Count.ShouldBe(4);
    }

    [Fact]
    public async Task Points_out_a_part_in_mid_air()
    {
        await Build(Table);

        (await Build("""{"add":[{"name":"vase","shape":"cone","diameter":80,"height":200,"at":[0,0,950]}]}"""))
            .Content.ShouldContain("Touching nothing, which may be a mistake: vase.");
    }

    [Fact]
    public async Task Changes_a_group_by_name_and_keeps_the_rest()
    {
        await Build(Table);
        await Build("""{"change":[{"name":"legs","diameter":"70","colour":"#333"}]}""");

        var leg = _store.Last.Parts[1];
        leg.Diameter.ShouldBe(70);
        leg.Height.ShouldBe(720);
        leg.Colour.ShouldBe("#333333");
        leg.Mirror.ShouldBe("xy");
    }

    [Fact]
    public async Task Scales_a_whole_model_and_leaves_it_on_the_ground()
    {
        await Build(Table);
        await Build("""{"change":[{"name":"all","scale":0.5}]}""");

        var size = PartGeometry.Extent(_store.Last.Parts)!.Value;
        size.Min.Z.ShouldBe(0, 0.01);
        size.Size.X.ShouldBe(600, 0.01);
        size.Size.Z.ShouldBe(375, 0.01);
    }

    [Fact]
    public void Moves_several_parts_together_but_never_onto_one_spot()
    {
        var parts = Parts(
            new() { Name = "a", Group = "pair", At = [0, 0, 10] },
            new() { Name = "b", Group = "pair", At = [50, 0, 10] });

        var moved = DesignEditor.Apply(parts, new() { Change = [new() { Name = "pair", At = [5, 5, 5], Move = [0, 0, 7] }] });

        moved.Parts.Select(p => p.At![0]).ShouldBe([0, 50]);
        moved.Parts.ShouldAllBe(p => p.At![2] == 17);
        moved.Problems.ShouldHaveSingleItem().ShouldContain("\"at\" was ignored");
    }

    [Fact]
    public void Does_what_it_can_and_reports_the_rest()
    {
        var edited = DesignEditor.Apply([], new()
        {
            Add =
            [
                new() { Name = "good", Shape = "cube", Width = 10 },
                new() { Name = "odd", Shape = "banana" },
                new() { Name = "thin", Shape = "tube", Diameter = 10, InnerDiameter = 12 },
                new() { Name = "minus", Shape = "box", Width = -4 },
                new() { Name = "good", Shape = "sphere" },
            ],
            Remove = ["nothing here"],
        });

        edited.Parts.Select(p => p.Name).ShouldBe(["good", "good 2"]);
        edited.Problems.Count.ShouldBe(4);
        edited.Parts[0].ShouldSatisfyAllConditions(p => p.Depth.ShouldBe(10), p => p.Height.ShouldBe(10));
    }

    [Fact]
    public void Limits_how_much_there_is_to_draw()
    {
        var many = Enumerable.Range(0, 5).Select(i => new DesignPart { Name = $"p{i}", Repeat = new(150, [5, 0, 0]) }).ToList();

        var edited = DesignEditor.Apply([], new() { Add = many });

        edited.Parts.Count.ShouldBe(4);
        edited.Problems.ShouldHaveSingleItem().ShouldContain("600");
        DesignEditor.Apply([], new() { Add = [new() { Name = "p", Repeat = new(100_000) }] }).Parts.ShouldBeEmpty();
    }

    [Fact]
    public void A_count_on_its_own_makes_an_even_circle()
    {
        var spoke = Parts(new DesignPart { Name = "spoke", At = [30, 0, 0], Repeat = new(4) })[0];

        var centres = PartGeometry.Placements(spoke).Select(m => (MathF.Round(m.M41), MathF.Round(m.M42)));

        centres.ShouldBe([(30, 0), (0, 30), (-30, 0), (0, -30)]);
    }

    [Theory]
    [InlineData(4, 10, 10)]
    [InlineData(6, 11.547, 10)]
    public void Flat_sides_are_measured_across(int sides, double x, double y)
    {
        var nut = Parts(new DesignPart { Name = "nut", Shape = "cylinder", Diameter = 10, Sides = sides })[0];

        PartGeometry.Extent(nut).Size.X.ShouldBe((float)x, 0.01f);
        PartGeometry.Extent(nut).Size.Y.ShouldBe((float)y, 0.01f);
    }

    [Fact]
    public void Turning_goes_about_x_then_y_then_z()
    {
        // Laid along x, then swung round to y. The other order would leave it on x.
        var rod = Parts(new DesignPart { Name = "rod", Shape = "cylinder", Diameter = 2, Height = 100, Rotate = [0, 90, 90] })[0];

        PartGeometry.Extent(rod).Size.Y.ShouldBe(100, 0.01f);
    }

    [Fact]
    public void Another_shapes_word_for_a_size_still_works()
    {
        var parts = Parts(
            new() { Name = "ball", Shape = "sphere", Diameter = 30 },
            new() { Name = "rod", Shape = "cylinder", Width = 8, Height = 50 });

        parts[0].Depth.ShouldBe(30);
        parts[1].Diameter.ShouldBe(8);

        var turned = DesignEditor.Apply(parts, new() { Change = [new() { Name = "rod", Shape = "box" }] }).Parts[1];
        (turned.Width, turned.Height, turned.Diameter).ShouldBe((8, 50, null));
    }

    [Fact]
    public void A_hole_has_to_go_through_something()
    {
        var plate = new DesignPart { Name = "plate", Width = 50, Depth = 50, Height = 5 };
        var hole = new DesignPart { Name = "hole", Shape = "cylinder", Diameter = 6, Height = 10, CutFrom = "plate" };

        DesignEditor.Apply([], new() { Add = [hole, plate] }).Problems.ShouldBeEmpty();
        DesignEditor.Apply([], new() { Add = [plate, hole with { CutFrom = "lid" }] }).Problems.ShouldHaveSingleItem().ShouldContain("lid");

        // A hole takes up no room of its own.
        PartGeometry.Extent(Parts(plate, hole))!.Value.Size.Z.ShouldBe(5, 0.01f);
    }

    [Fact]
    public async Task Every_open_workshop_sees_what_ada_does_and_nobody_elses()
    {
        var mine = _hub.Watch(_owner.AccountId, null);
        var theirs = _hub.Watch(Guid.NewGuid(), null);

        await Build(Table);

        mine.Events.TryRead(out var started).ShouldBeTrue();
        started!.Follow.ShouldBeTrue();
        mine.Events.TryRead(out var built).ShouldBeTrue();
        built!.Design!.Parts.Count.ShouldBe(2);
        mine.Open.ShouldBe(built.DesignId);
        theirs.Events.TryRead(out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Knows_what_this_means_only_while_the_workshop_is_open()
    {
        await Build(Table);
        (await _workshop.DescribeAsync(TestContext.Current.CancellationToken)).ShouldBeNull();

        var watcher = _hub.Watch(_owner.AccountId, _store.Last.Id);
        _hub.Select(_owner.AccountId, new(_store.Last.Id, "leg"));

        var said = (await _workshop.DescribeAsync(TestContext.Current.CancellationToken)).ShouldNotBeNull();
        said.ShouldContain("\"name\":\"leg\"");
        said.ShouldContain("They have selected \"leg\"");

        _hub.Leave(watcher);
        (await _workshop.DescribeAsync(TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task Works_on_the_model_on_screen_rather_than_the_latest()
    {
        await Build(Table);
        var table = _store.Last.Id;
        await Build("""{"new_model":"Lamp","add":[{"name":"base","shape":"disc"}]}""");
        _hub.Watch(_owner.AccountId, table);

        await Build("""{"add":[{"name":"shelf","shape":"box","at":[0,0,300]}]}""");

        _store.All[table].Parts.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Refuses_arguments_of_the_wrong_kind_without_throwing()
    {
        (await Build("""{"new_model":"X","add":"a chair"}""")).Ok.ShouldBeFalse();
        (await Build("""{}""")).Ok.ShouldBeFalse();
        _store.All.ShouldBeEmpty();
    }

    [Fact]
    public async Task Deletes_a_model_only_after_asking()
    {
        await Build(Table);
        var turn = new AssistantTurnContext(TimeProvider.System);
        var tool = new DeleteDesignTool(_workshop, turn);

        (await Run(tool, """{"model":"table","confirmed":true}""")).Ok.ShouldBeFalse();
        turn.PreviousReply = "Delete the 3D model Table?";
        (await Run(tool, """{"model":"table","confirmed":true}""")).Ok.ShouldBeTrue();
        _store.All.ShouldBeEmpty();
    }

    [Fact]
    public void Tool_names_and_schemas_are_what_the_app_and_the_model_expect()
    {
        var turn = new AssistantTurnContext(TimeProvider.System);

        IAssistantTool[] tools =
            [new BuildDesignTool(_workshop, turn), new ViewDesignTool(_workshop), new UndoDesignTool(_workshop), new DeleteDesignTool(_workshop, turn)];

        foreach (var tool in tools)
        {
            tool.Name.ShouldEndWith(DesignTool.NameSuffix);
            using var schema = JsonDocument.Parse(tool.JsonSchema);
            schema.RootElement.GetProperty("type").GetString().ShouldBe("object");
        }

        using var build = JsonDocument.Parse(tools[0].JsonSchema);
        build.RootElement.GetProperty("properties").GetProperty("add").GetProperty("items").GetProperty("properties")
            .GetProperty("shape").GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ShouldBe(Shapes.All);
    }

    private static IReadOnlyList<DesignPart> Parts(params DesignPart[] parts)
    {
        var edited = DesignEditor.Apply([], new() { Add = parts });
        edited.Problems.ShouldBeEmpty();
        return edited.Parts;
    }

    private Task<ToolResult> Build(string arguments) =>
        Run(new BuildDesignTool(_workshop, new AssistantTurnContext(TimeProvider.System)), arguments);

    private static async Task<ToolResult> Run(IAssistantTool tool, string arguments)
    {
        using var document = JsonDocument.Parse(arguments);
        return await tool.InvokeAsync(document.RootElement, TestContext.Current.CancellationToken);
    }

    private sealed class Owner : IAccountContext
    {
        public Guid AccountId { get; } = Guid.NewGuid();

        public bool IsAuthenticated => true;
    }

    /// <summary>Designs in memory, without the undo that belongs to the SQL store.</summary>
    private sealed class ShedStore : IDesignStore
    {
        public Dictionary<Guid, DesignDto> All { get; } = [];

        public DesignDto Last => All.Values.MaxBy(d => d.UpdatedUtc)!;

        public Task<DesignDto> CreateAsync(string? title, CancellationToken cancellationToken)
        {
            var design = new DesignDto(Guid.NewGuid(), title ?? "Untitled", [], 0, false, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
            return Task.FromResult(All[design.Id] = design);
        }

        public Task<DesignDto?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(All.GetValueOrDefault(id));

        public Task<IReadOnlyList<DesignSummaryDto>> ListAsync(int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DesignSummaryDto>>(
                [.. All.Values.OrderByDescending(d => d.UpdatedUtc).Select(d => new DesignSummaryDto(d.Id, d.Title, d.Parts.Count, d.UpdatedUtc))]);

        public Task<DesignChangeResult?> ChangeAsync(Guid id, DesignChange change, CancellationToken cancellationToken)
        {
            var edited = DesignEditor.Apply(All[id].Parts, change);
            All[id] = All[id] with { Parts = edited.Parts, Version = All[id].Version + 1, UpdatedUtc = DateTimeOffset.UtcNow };
            return Task.FromResult<DesignChangeResult?>(new(All[id], edited.Problems, edited.Touched));
        }

        public Task<DesignDto?> UndoAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(All.Remove(id));
    }
}
