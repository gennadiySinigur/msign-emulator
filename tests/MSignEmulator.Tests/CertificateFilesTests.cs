using MSignEmulator.Certificates;

namespace MSignEmulator.Tests;

public sealed class CertificateFilesTests
{
    [Fact]
    public void Restart_keeps_the_ca_and_the_demo_certificate()
    {
        var path = Directory.CreateTempSubdirectory("msign-emulator-").FullName;
        try
        {
            var first = CertificateFiles.LoadOrCreate(path, []);
            var ca = File.ReadAllText(Path.Combine(path, "certs", "ca.crt"));

            var second = CertificateFiles.LoadOrCreate(path, ["msign"]);

            Assert.Equal(first.Demo.SerialNumber, second.Demo.SerialNumber);
            Assert.Equal(ca, File.ReadAllText(Path.Combine(path, "certs", "ca.crt")));
            Assert.True(second.Server.MatchesHostname("msign"));
            Assert.True(second.Server.MatchesHostname("localhost"));
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Theory]
    [InlineData("0A1B")]
    [InlineData("a:1b")]
    [InlineData("00 0a 1b")]
    public void Serial_number_can_be_written_in_any_common_form(string serial)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => new ClientSystems([new("first", "0A:1B"), new("second", serial)]));

        Assert.Contains("registered twice", exception.Message);
    }
}
