using AxisCAD.Commands;

namespace AxisCAD.Commands.Tests;

public class CommandRegistryTests
{
    private static CommandRegistry Create()
    {
        var r = new CommandRegistry();
        r.Register(new CommandDescriptor("LINE", ["L"], "Draw line segments"));
        r.Register(new CommandDescriptor("PLINE", ["PL"], "Draw a polyline"));
        r.Register(new CommandDescriptor("CIRCLE", ["C"], "Draw a circle"));
        return r;
    }

    [Theory]
    [InlineData("line", "LINE")]
    [InlineData("L", "LINE")]
    [InlineData(" pl ", "PLINE")]
    [InlineData("Circle", "CIRCLE")]
    public void Names_and_aliases_resolve_case_insensitively(string token, string expected)
    {
        Assert.True(Create().TryResolve(token, out var d));
        Assert.Equal(expected, d.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("LIN")]
    [InlineData("TRIM")]
    public void Unknown_tokens_do_not_resolve(string? token) => Assert.False(Create().TryResolve(token, out _));

    [Fact]
    public void Alias_collision_is_reported_and_registry_unchanged()
    {
        var r = Create();
        var ex = Assert.Throws<CommandRegistrationException>(() =>
            r.Register(new CommandDescriptor("COPY", ["c"], "Copy objects")));
        Assert.Contains("CIRCLE", ex.Message, StringComparison.Ordinal);
        Assert.False(r.TryResolve("COPY", out _));
        Assert.Equal(3, r.Commands.Count);
    }

    [Fact]
    public void Invalid_tokens_are_rejected()
    {
        var r = new CommandRegistry();
        Assert.Throws<CommandRegistrationException>(() => r.Register(new CommandDescriptor("BAD NAME", [], "x")));
        Assert.Throws<CommandRegistrationException>(() => r.Register(new CommandDescriptor("OK", ["o", "O"], "x")));
    }

    [Fact]
    public void Completion_lists_supported_commands_only()
    {
        var names = Create().Complete("p").Select(d => d.Name).ToArray();
        Assert.Equal(["PLINE"], names);
        Assert.Empty(Create().Complete("z"));
        Assert.Empty(Create().Complete("  "));
    }
}
