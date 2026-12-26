using Docker.DotNet.Models;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Images;

namespace MSignEmulator.Testcontainers;

/// <summary>Configures an <see cref="MSignEmulatorContainer" />.</summary>
public sealed class MSignEmulatorBuilder
    : ContainerBuilder<MSignEmulatorBuilder, MSignEmulatorContainer, MSignEmulatorConfiguration>
{
    internal const ushort ApiPort = 8443;
    internal const ushort WebPort = 8444;

    /// <summary>Creates a builder for the given emulator image.</summary>
    public MSignEmulatorBuilder(string image) : this(new MSignEmulatorConfiguration()) =>
        DockerResourceConfiguration = Init().WithImage(image).DockerResourceConfiguration;

    private MSignEmulatorBuilder(MSignEmulatorConfiguration configuration) : base(configuration) =>
        DockerResourceConfiguration = configuration;

    /// <inheritdoc />
    protected override MSignEmulatorConfiguration DockerResourceConfiguration { get; }

    /// <summary>Ends every request in this way without a person, unless a scenario says otherwise.</summary>
    public MSignEmulatorBuilder WithDefaultOutcome(SigningOutcome outcome) =>
        WithEnvironment("Emulator__DefaultOutcome", outcome.ToString());

    /// <summary>Changes a setting from the README, for example <c>PdfProfile</c>.</summary>
    public MSignEmulatorBuilder WithSetting(string name, string value) =>
        WithEnvironment($"Emulator__{name.Replace(":", "__")}", value);

    /// <inheritdoc />
    public override MSignEmulatorContainer Build()
    {
        Validate();
        return new MSignEmulatorContainer(DockerResourceConfiguration);
    }

    /// <inheritdoc />
    protected override MSignEmulatorBuilder Init() => base.Init()
        .WithPortBinding(ApiPort, true)
        .WithPortBinding(WebPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Application started"));

    /// <inheritdoc />
    protected override MSignEmulatorBuilder Clone(IResourceConfiguration<CreateContainerParameters> configuration) =>
        Merge(DockerResourceConfiguration, new MSignEmulatorConfiguration(configuration));

    /// <inheritdoc />
    protected override MSignEmulatorBuilder Clone(IContainerConfiguration configuration) =>
        Merge(DockerResourceConfiguration, new MSignEmulatorConfiguration(configuration));

    /// <inheritdoc />
    protected override MSignEmulatorBuilder Merge(MSignEmulatorConfiguration oldValue, MSignEmulatorConfiguration newValue) =>
        new(new MSignEmulatorConfiguration(oldValue, newValue));
}

/// <summary>Container configuration. The emulator adds nothing to the standard one.</summary>
public sealed class MSignEmulatorConfiguration : ContainerConfiguration
{
    internal MSignEmulatorConfiguration() { }

    internal MSignEmulatorConfiguration(IResourceConfiguration<CreateContainerParameters> configuration)
        : base(configuration) { }

    internal MSignEmulatorConfiguration(IContainerConfiguration configuration) : base(configuration) { }

    internal MSignEmulatorConfiguration(MSignEmulatorConfiguration oldValue, MSignEmulatorConfiguration newValue)
        : base(oldValue, newValue) { }
}
