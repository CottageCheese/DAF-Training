using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrainingProject.Api.Certificates;

namespace TrainingProject.Api.Tests.Certificates;

[Trait("Category", "Emulator")]
public class MailKitSmtpEmailSenderEmulatorTests : IAsyncLifetime
{
    private IContainer? _container;
    private int _smtpPort;
    private int _httpPort;
    private bool _started;

    public async Task InitializeAsync()
    {
        try
        {
            _container = new ContainerBuilder("mailhog/mailhog:latest")
                .WithPortBinding(1025, true)
                .WithPortBinding(8025, true)
                .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPath("/api/v2/messages").ForPort(8025)))
                .Build();
            await _container.StartAsync();
            _smtpPort = _container.GetMappedPublicPort(1025);
            _httpPort = _container.GetMappedPublicPort(8025);
            _started = true;
        }
        catch
        {
            _started = false;
        }
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
            await _container.DisposeAsync();
    }

    [SkippableFact]
    public async Task SendCertificateEmailAsync_SendsEmail_ViaMailHog()
    {
        Skip.IfNot(_started, "MailHog emulator unavailable");

        var options = Options.Create(new SmtpOptions
        {
            Host = "127.0.0.1",
            Port = _smtpPort,
            UseSsl = false,
            FromEmail = "sender@test.local",
            FromName = "Test Sender"
        });
        var sender = new MailKitSmtpEmailSender(options, NullLogger<MailKitSmtpEmailSender>.Instance);
        var certUri = new Uri("https://example.test/cert.pdf?sig=abc");

        await sender.SendCertificateEmailAsync(
            "alice@test.local", "Alice", "Fire Safety", certUri);

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_httpPort}") };
        var messages = await PollForMessages(http, expectedCount: 1);

        messages.Should().HaveCount(1);
        var msg = messages[0];
        msg.GetProperty("Content").GetProperty("Headers")
            .GetProperty("Subject")[0].GetString()
            .Should().Contain("Fire Safety");
        msg.GetProperty("Content").GetProperty("Headers")
            .GetProperty("To")[0].GetString()
            .Should().Contain("alice@test.local");
        msg.GetProperty("Content").GetProperty("Headers")
            .GetProperty("From")[0].GetString()
            .Should().Contain("sender@test.local");

        var body = msg.GetProperty("Content").GetProperty("Body").GetString() ?? "";
        body.Should().Contain("Alice");
        body.Should().Contain("Fire Safety");
        body.Should().Contain("example.test/cert.pdf");
    }

    [SkippableFact]
    public async Task SendCertificateEmailAsync_EncodesHtml_WhenDisplayNameAndTitleContainMarkup()
    {
        Skip.IfNot(_started, "MailHog emulator unavailable");

        var options = Options.Create(new SmtpOptions
        {
            Host = "127.0.0.1",
            Port = _smtpPort,
            UseSsl = false,
            FromEmail = "sender@test.local",
            FromName = "Test Sender"
        });
        var sender = new MailKitSmtpEmailSender(options, NullLogger<MailKitSmtpEmailSender>.Instance);
        var certUri = new Uri("https://example.test/cert.pdf?sig=abc");

        var craftedName = "<a href=\"http://evil.test\">pwn</a>";
        var craftedTitle = "Fire <script>alert(1)</script> Safety";

        await sender.SendCertificateEmailAsync(
            "victim@test.local", craftedName, craftedTitle, certUri);

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_httpPort}") };
        var messages = await PollForMessages(http, expectedCount: 1);

        messages.Should().HaveCount(1);
        var msg = messages[0];

        var body = msg.GetProperty("Content").GetProperty("Body").GetString() ?? "";
        body.Should().NotContain("href=\"http://evil.test\"");
        body.Should().NotContain("<script>alert(1)</script>");
        body.Should().Contain("&lt;a");
        body.Should().Contain("&lt;script&gt;");
    }

    [SkippableFact]
    public async Task SendCertificateEmailAsync_StripsCrLf_FromTrainingTitleInSubject()
    {
        Skip.IfNot(_started, "MailHog emulator unavailable");

        var options = Options.Create(new SmtpOptions
        {
            Host = "127.0.0.1",
            Port = _smtpPort,
            UseSsl = false,
            FromEmail = "sender@test.local",
            FromName = "Test Sender"
        });
        var sender = new MailKitSmtpEmailSender(options, NullLogger<MailKitSmtpEmailSender>.Instance);
        var certUri = new Uri("https://example.test/cert.pdf");

        var craftedTitle = "Fire Safety\r\nBcc: attacker@evil.test";

        await sender.SendCertificateEmailAsync(
            "victim@test.local", "Bob", craftedTitle, certUri);

        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_httpPort}") };
        var messages = await PollForMessages(http, expectedCount: 1);

        messages.Should().HaveCount(1);
        var headers = messages[0].GetProperty("Content").GetProperty("Headers");
        var subject = headers.GetProperty("Subject")[0].GetString() ?? "";

        subject.Should().NotContain("\r");
        subject.Should().NotContain("\n");
        subject.Should().Contain("Fire SafetyBcc: attacker@evil.test");
        headers.TryGetProperty("Bcc", out _).Should().BeFalse();
    }

    private static async Task<List<JsonElement>> PollForMessages(HttpClient http, int expectedCount)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            var doc = await http.GetFromJsonAsync<JsonElement>("/api/v2/messages");
            var items = doc.GetProperty("items");
            if (items.GetArrayLength() >= expectedCount)
                return items.EnumerateArray().ToList();
            await Task.Delay(250);
        }
        return new List<JsonElement>();
    }
}
