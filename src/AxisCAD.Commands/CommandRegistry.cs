namespace AxisCAD.Commands;

/// <summary>
/// Describes a command name, its aliases and a one-line summary for autocomplete/tooltips.
/// <paramref name="Factory"/> creates a fresh session per invocation. <paramref name="Repeatable"/> controls
/// whether idle Enter may repeat it (undo/redo and file operations are not repeated).
/// </summary>
public sealed record CommandDescriptor(
    string Name,
    IReadOnlyList<string> Aliases,
    string Summary,
    Func<CadCommand>? Factory = null,
    bool Repeatable = true);

/// <summary>
/// Single registry shared by toolbar, keyboard alias and command line dispatch (docs/COMMANDS.md).
/// Lookup is case-insensitive; collisions between names and aliases are rejected when registering.
/// </summary>
public sealed class CommandRegistry
{
    private readonly Dictionary<string, CommandDescriptor> _byToken = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<CommandDescriptor> _ordered = [];

    public IReadOnlyList<CommandDescriptor> Commands => _ordered;

    public void Register(CommandDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var tokens = new[] { descriptor.Name }.Concat(descriptor.Aliases).ToList();
        foreach (var token in tokens)
        {
            ValidateToken(token);
        }

        var duplicateWithin = tokens.GroupBy(t => t, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicateWithin is not null)
        {
            throw new CommandRegistrationException($"Command '{descriptor.Name}' lists '{duplicateWithin.Key}' more than once.");
        }

        foreach (var token in tokens)
        {
            if (_byToken.TryGetValue(token, out var existing))
            {
                throw new CommandRegistrationException(
                    $"'{token}' for command '{descriptor.Name}' collides with command '{existing.Name}'.");
            }
        }

        foreach (var token in tokens)
        {
            _byToken[token] = descriptor;
        }

        _ordered.Add(descriptor);
    }

    public bool TryResolve(string? token, out CommandDescriptor descriptor)
    {
        descriptor = null!;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        if (_byToken.TryGetValue(token.Trim(), out var found))
        {
            descriptor = found;
            return true;
        }

        return false;
    }

    /// <summary>Supported commands whose name or alias starts with the prefix, ordered by name.</summary>
    public IReadOnlyList<CommandDescriptor> Complete(string prefix)
    {
        var p = prefix.Trim();
        if (p.Length == 0)
        {
            return [];
        }

        return _ordered
            .Where(d => d.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase)
                        || d.Aliases.Any(a => a.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(d => d.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Letters, digits and '_', with an optional leading '-': by convention "-NAME" is the command-line version of a
    /// command whose plain name opens a dialog (D-061).
    /// </summary>
    private static void ValidateToken(string token)
    {
        var body = token is ['-', .. var rest] ? rest : token;
        if (string.IsNullOrWhiteSpace(body) || body.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
        {
            throw new CommandRegistrationException($"'{token}' is not a valid command token (letters, digits and '_', optionally after one leading '-').");
        }
    }
}

public sealed class CommandRegistrationException : Exception
{
    public CommandRegistrationException()
    {
    }

    public CommandRegistrationException(string message)
        : base(message)
    {
    }

    public CommandRegistrationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
