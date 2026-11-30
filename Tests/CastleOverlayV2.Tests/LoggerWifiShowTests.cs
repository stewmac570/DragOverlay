using CastleOverlayV2.Services;

namespace CastleOverlayV2.Tests;

public sealed class LoggerWifiShowTests
{
    [Fact]
    public void Show_reply_gives_each_network_with_its_password_and_the_update_password()
    {
        var read = BigLoggerWifiSettings.ParseShow(new[]
        {
            "Network: Home WiFi|gumtree42", "Network: Phone hotspot|stew|phone", "Update password: otapass9", "END",
        });

        Assert.True(read.PasswordsSupported);
        Assert.Equal(new[] { "Home WiFi", "Phone hotspot" }, read.Networks.Select(n => n.Name));
        Assert.Equal("gumtree42", read.Networks[0].Password);
        Assert.Equal("stew|phone", read.Networks[1].Password);   // only the first | splits name from password
        Assert.Equal("otapass9", read.UpdatePassword);
    }

    [Fact]
    public void Show_reply_with_no_update_password_leaves_it_null_and_an_open_network_has_a_blank_password()
    {
        var read = BigLoggerWifiSettings.ParseShow(new[] { "Network: Cafe|", "END" });

        Assert.Equal("", read.Networks[0].Password);
        Assert.Null(read.UpdatePassword);
    }

    [Fact]
    public void List_reply_gives_names_only()
    {
        var names = BigLoggerWifiSettings.ParseList(new[] { "Network: Home WiFi", "Network: Track WiFi", "END" });

        Assert.Equal(new[] { "Home WiFi", "Track WiFi" }, names);
    }

    [Fact]
    public void New_firmware_answers_show_with_passwords()
    {
        var transport = new ScriptedTransport("BIGLOGGER 1", "Network: Home WiFi|gumtree42", "Update password: otapass9", "END");
        using var client = Client(transport);
        client.Connect();

        var read = new BigLoggerWifiSettings(client).Show();

        Assert.Equal(new[] { "id", "wifi show" }, transport.Writes);
        Assert.True(read.PasswordsSupported);
        Assert.Equal("gumtree42", read.Networks[0].Password);
        Assert.Equal("otapass9", read.UpdatePassword);
    }

    [Theory]
    [InlineData("WiFi commands: status, list, add NAME|PASS, remove NAME, otapass PASS")]
    [InlineData("Commands: status, live, list, dump N, dumpall, erase all")]
    [InlineData("ERROR: unknown command")]
    public void Older_firmware_falls_back_to_list_and_reports_no_passwords(string helpLine)
    {
        var transport = new ScriptedTransport("BIGLOGGER 1", helpLine, "Network: Home WiFi", "Network: Track WiFi", "END");
        using var client = Client(transport);
        client.Connect();

        var read = new BigLoggerWifiSettings(client).Show();

        Assert.Equal(new[] { "id", "wifi show", "wifi list" }, transport.Writes);
        Assert.False(read.PasswordsSupported);
        Assert.Equal(new[] { "Home WiFi", "Track WiFi" }, read.Networks.Select(n => n.Name));
        Assert.All(read.Networks, n => Assert.Null(n.Password));
        Assert.Null(read.UpdatePassword);
    }

    private static MiniLoggerUsb Client(ScriptedTransport transport) =>
        new(new Discovery(), new Factory(transport), new NoDelay());

    private sealed class Discovery : IMiniLoggerPortDiscovery
    {
        public IReadOnlyList<string> FindCandidatePorts() => new[] { "COM7" };
    }

    private sealed class Factory(ScriptedTransport transport) : IMiniLoggerTransportFactory
    {
        public IMiniLoggerLineTransport Create() => transport;
    }

    private sealed class NoDelay : IMiniLoggerDelay
    {
        public void Wait(TimeSpan delay, CancellationToken cancellationToken) => cancellationToken.ThrowIfCancellationRequested();
    }

    private sealed class ScriptedTransport(params string[] replies) : IMiniLoggerLineTransport
    {
        private readonly Queue<string> _replies = new(replies);
        public List<string> Writes { get; } = new();
        public void Open(string portName, int baudRate, bool dtrEnable, bool rtsEnable) { }
        public void DiscardInput() { }
        public void WriteLine(string line) => Writes.Add(line);
        public string? ReadLine(TimeSpan timeout, CancellationToken cancellationToken) =>
            _replies.Count == 0 ? null : _replies.Dequeue();
        public byte[]? ReadBytes(int count, TimeSpan timeout, CancellationToken cancellationToken) => null;
        public void Close() { }
        public void Dispose() { }
    }
}
