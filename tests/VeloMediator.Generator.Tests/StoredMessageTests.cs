using System.Globalization;
using Microsoft.CodeAnalysis;

namespace VeloMediator.Generator.Tests;

/// <summary>Changes that messages in an outbox cannot follow.</summary>
public sealed class StoredMessageTests
{
    private const string Types = " public enum Color { Red, Green } public sealed record Line(string Sku, int Count); public record Shape; public sealed record Circle(int Radius) : Shape;";

    private static string Message(string members, string more = "") => $"using System.Collections.Generic; using System.Text.Json.Serialization; [MessageName(\"placed.v1\")] public sealed record Placed({members}) : IOutboxMessage {{ {more} }}";

    private static string File(string source) => Compiler.UpdateStored(Compiler.Create(source), null)!;

    private static async Task<string[]> Change(string before, string after)
        => [.. (await Compiler.AnalyzeStored(Compiler.Create(after), File(before))).Select(static d => $"{d.Id} {d.GetMessage(CultureInfo.InvariantCulture)}")];

    [Fact]
    public void The_file_describes_what_json_reads()
    {
        const string Source = """
            using System; using System.Collections.Generic; using System.Text.Json.Serialization;
            public enum Color { Red, Green = 5 }
            [JsonConverter(typeof(JsonStringEnumConverter<Size>))] public enum Size { Small }
            [JsonDerivedType(typeof(Circle), "circle")] public abstract class Shape { public string? Name { get; set; } }
            public sealed class Circle : Shape { public double Radius { get; init; } }
            public sealed class Node { public List<Node> Children { get; set; } = []; }
            public sealed record Line(string Sku, int Count);
            public abstract record Base { public Guid Tenant { get; init; } }
            [MessageName("b.v1")] public sealed record B(
                [property: JsonPropertyName("id")] int Number, DateTimeOffset? At, Color Color, Size Size, IReadOnlyList<Line> Lines, string[]? Tags,
                Dictionary<string, decimal> Prices, byte[] Hash, Shape Shape, Node Tree) : Base, IOrderedMessage
            {
                public string OrderingKey => $"{Number}";
                [JsonIgnore] public string Secret { get; init; } = "";
                [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Note { get; init; }
                [JsonInclude] internal int Included { get; init; }
                internal int Hidden { get; init; }
                public static int Count { get; set; }
            }
            [MessageName("a.v1")] internal sealed record A : IOutboxMessage;
            public sealed record NotStored(int X) : INotification;
            """;
        Assert.Equal(
            """
            # The form of the messages that this project stores in an outbox. Commit this file.
            # To update it: dotnet build -p:VeloMediatorUpdateStoredMessages=true

            a.v1

            b.v1
              Tenant: System.Guid
              id: int
              At: System.DateTimeOffset?
              Color: enum(Red = 0, Green = 5)
              Size: enum as text(Small = 0)
              Lines: list
              Lines[]: object
              Lines[].Sku: string
              Lines[].Count: int
              Tags: list?
              Tags[]: string
              Prices: map by string
              Prices{}: decimal
              Hash: bytes
              Shape: object
              Shape.Name: string?
              Shape<circle>: object
              Shape<circle>.Name: string?
              Shape<circle>.Radius: double
              Tree: object
              Tree.Children: list
              Tree.Children[]: same as Tree
              Note: string?
              Included: int
            """, File(Source));
    }

    [Fact]
    public async Task A_project_without_the_file_is_not_checked_and_one_without_messages_gets_none()
    {
        Assert.Empty(await Compiler.Analyze(Message("int X")));
        Assert.Null(Compiler.UpdateStored(Compiler.Create("public sealed record Placed : INotification;"), null));
    }

    [Theory]
    [InlineData("int X", "int X")]
    [InlineData("int X, string Y", "string Y, int X")]
    [InlineData("List<Line> X", "Line[] X")]
    public async Task The_same_form_is_silent(string before, string after) => Assert.Empty(await Change(Message(before) + Types, Message(after) + Types));

    [Theory]
    [InlineData("int X", "long X")]
    [InlineData("int X", "decimal? X")]
    [InlineData("byte X", "short X")]
    [InlineData("float X", "double X")]
    [InlineData("System.Guid X", "string X")]
    [InlineData("string X", "string? X")]
    [InlineData("int X", "int X, int? Y")]
    [InlineData("int X", "int X, int Y = 5")]
    [InlineData("int X, int Y", "int X")]
    [InlineData("Color X", "Bigger X")]
    public async Task A_change_that_old_messages_can_follow_must_only_be_recorded(string before, string after)
    {
        const string More = Types + " public enum Bigger { Red, Green, Blue }";
        var problem = Assert.Single(await Change(Message(before) + More, Message(after) + More));
        Assert.StartsWith("VMED039", problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("int X", "string X", "'X' was 'int' and is now 'string'")]
    [InlineData("long X", "int X", "'X' was 'long' and is now 'int'")]
    [InlineData("int X", "uint X", "'X' was 'int' and is now 'uint'")]
    [InlineData("string? X", "string X", "'X' was 'string?' and is now 'string'")]
    [InlineData("int X", "int X, int Y", "'Y' is new, and old messages have no value for it")]
    [InlineData("int X", "int Y", "'Y' is new and 'X' is gone")]
    [InlineData("int X", "int? Y", "'Y' is new and 'X' is gone")]
    [InlineData("Color X", "Fewer X", "'X' was 'enum(Red = 0, Green = 1)' and is now 'enum(Red = 0)'")]
    [InlineData("Color X", "Moved X", "is now 'enum(Green = 0, Red = 1)'")]
    [InlineData("Line X", "Other X", "'X.Weight' is new, and old messages have no value for it")]
    [InlineData("List<Line> X", "List<Other> X", "'X[].Weight' is new")]
    [InlineData("Dictionary<string, int> X", "Dictionary<string, string> X", "'X{}' was 'int' and is now 'string'")]
    [InlineData("Line X", "Line[] X", "'X' was 'object' and is now 'list'")]
    public async Task A_change_that_old_messages_cannot_follow_is_reported_once(string before, string after, string expected)
    {
        const string More = Types + " public enum Fewer { Red } public enum Moved { Green, Red } public sealed record Other(string Sku, int Count, int Weight);";
        var problem = Assert.Single(await Change(Message(before) + More, Message(after) + More));
        Assert.StartsWith("VMED038", problem, StringComparison.Ordinal);
        Assert.Contains(expected, problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public int Y { get; init; }", "VMED038")]
    [InlineData("public required string? Y { get; init; }", "VMED038")]
    [InlineData("[JsonRequired] public string? Y { get; init; }", "VMED038")]
    [InlineData("public int Y { get; init; } = 5;", "VMED039")]
    [InlineData("public string? Y { get; init; }", "VMED039")]
    public async Task A_new_property_needs_a_value_for_old_messages(string property, string expected)
        => Assert.StartsWith(expected, Assert.Single(await Change(Message("int X"), Message("int X", property))), StringComparison.Ordinal);

    [Fact]
    public async Task A_kind_of_object_that_is_gone_is_reported()
    {
        const string Attribute = " [JsonDerivedType(typeof(Circle), \"circle\")] public record Shape; public sealed record Circle(int Radius) : Shape;";
        var before = Message("Shape X") + Attribute;
        Assert.Contains("'X<circle>' is gone", Assert.Single(await Change(before, Message("Shape X") + " public record Shape;")), StringComparison.Ordinal);
        Assert.StartsWith("VMED039", Assert.Single(await Change(Message("Shape X") + " public record Shape;", before)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_message_that_is_gone_is_reported_in_the_file()
    {
        var file = File(Message("int X"));
        var gone = Assert.Single(await Compiler.AnalyzeStored(Compiler.Create(Message("int X").Replace("placed.v1", "placed.v2", StringComparison.Ordinal)), file), static d => d.Id == "VMED040");
        Assert.EndsWith("stored-messages.txt", gone.Location.GetLineSpan().Path, StringComparison.Ordinal);
        Assert.Equal(3, gone.Location.GetLineSpan().StartLinePosition.Line);
    }

    [Fact]
    public async Task An_update_adds_what_is_safe_and_keeps_what_needs_a_decision()
    {
        const string Second = " [MessageName(\"paid.v1\")] public sealed record Paid(int X{0}) : IOutboxMessage;";
        var before = File(Message("int X") + Second.Replace("{0}", "", StringComparison.Ordinal) + " [MessageName(\"old.v1\")] public sealed record Old(int X) : IOutboxMessage;");
        var changed = Compiler.Create(Message("string X") + Second.Replace("{0}", ", int? Y", StringComparison.Ordinal));
        var after = Compiler.UpdateStored(changed, before)!;
        Assert.Equal(before.Replace("paid.v1\n  X: int", "paid.v1\n  X: int\n  Y: int?", StringComparison.Ordinal), after);
        Assert.Equal(["VMED038", "VMED040"], (await Compiler.AnalyzeStored(changed, after)).Select(static d => d.Id).Order());

        // During the update itself, a missing record is not reported: the build must succeed to write it.
        Assert.Equal(["VMED038", "VMED040"], (await Compiler.AnalyzeStored(changed, before, update: true)).Select(static d => d.Id).Order());
        Assert.Equal(["VMED038", "VMED039", "VMED040"], (await Compiler.AnalyzeStored(changed, before)).Select(static d => d.Id).Order());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_message_from_a_contracts_project_belongs_to_the_project_that_handles_it(bool asReference)
    {
        const string Handler = "public sealed class H : INotificationHandler<Contracts.Placed> { public ValueTask Handle(Contracts.Placed n, CancellationToken c) => default; } [MediatorModule] public sealed partial class M;";
        static string Contract(string members) => $"namespace Contracts; [MessageName(\"placed.v1\")] public sealed record Placed({members}) : IOutboxMessage {{ public string Text {{ get; init; }} = \"\"; }}";
        Microsoft.CodeAnalysis.CSharp.CSharpCompilation Host(string members) => Compiler.Create("Host", [Compiler.Project("Contracts", asReference, [], Contract(members))], [Handler]);
        var file = Compiler.UpdateStored(Host("int X"), null)!;
        Assert.Contains("placed.v1\n  X: int\n  Text: string", file, StringComparison.Ordinal);
        Assert.Equal(["VMED038"], (await Compiler.AnalyzeStored(Host("int X, int Y"), file)).Select(static d => d.Id));
        Assert.Empty((await Compiler.AnalyzeStored(Host("int X"), file)).Where(static d => d.Id != "CS8795"));

        // One with a module checks its messages itself.
        var module = Compiler.Project("Orders", asReference, [], "namespace Contracts; [MediatorModule] public sealed partial class OrdersModule; [MessageName(\"placed.v1\")] public sealed record Placed(int X) : IOutboxMessage; internal sealed class Own : INotificationHandler<Placed> { public ValueTask Handle(Placed n, CancellationToken c) => default; }");
        Assert.Null(Compiler.UpdateStored(Compiler.Create("Host", [module], [Handler]), null));
    }

    [Fact]
    public async Task The_reason_is_turkish_in_a_turkish_build()
    {
        var problem = Assert.Single(await Compiler.AnalyzeStored(Compiler.Create(Message("int Y")), File(Message("int X"))));
        Assert.Contains("'Y' yeni, 'X' ise artık yok", problem.GetMessage(CultureInfo.GetCultureInfo("tr-TR")), StringComparison.Ordinal);
    }
}
