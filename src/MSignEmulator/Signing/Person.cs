namespace MSignEmulator.Signing;

/// <summary>A fictional signer.</summary>
public sealed class Person
{
    public string Name { get; set; } = "";
    public string Idnp { get; set; } = "";

    public static bool IsIdnp(string? value) => value is { Length: 13 } && value.All(char.IsAsciiDigit);
}

public sealed class TestPersons
{
    private static readonly Person[] Defaults =
    [
        new() { Name = "Ana Test", Idnp = "2000000000001" },
        new() { Name = "Ion Exemplu", Idnp = "2000000000002" },
    ];

    private readonly Person[] _all;

    public TestPersons(EmulatorOptions options)
    {
        _all = options.Persons.Length > 0 ? options.Persons : Defaults;
        if (_all.FirstOrDefault(p => !Person.IsIdnp(p.Idnp) || string.IsNullOrWhiteSpace(p.Name)) is { } bad)
            throw new InvalidOperationException($"Test person '{bad.Name}' needs a name and an IDNP of 13 digits.");
    }

    /// <summary>Applications can expect any IDNP, so an unknown one is a valid signer too.</summary>
    public Person Get(string idnp) => _all.FirstOrDefault(p => p.Idnp == idnp) ?? new() { Name = "Test Person", Idnp = idnp };

    /// <summary>People to choose from, the expected signer first.</summary>
    public IEnumerable<Person> For(string? expectedIdnp) => expectedIdnp is null
        ? _all
        : _all.Where(p => p.Idnp != expectedIdnp).Prepend(Get(expectedIdnp));
}
