#:sdk Microsoft.NET.Sdk.Web
#:package ARSoft.Tools.Net@3.6.1
#:package Microsoft.EntityFrameworkCore.InMemory@9.0.8
#:property PublishAot=false

using ARSoft.Tools.Net;
using ARSoft.Tools.Net.Dns;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<ApplicationDbContext>(options =>
            options.UseInMemoryDatabase("MyDatabase"));
builder.Services.AddHostedService<DnsService>();

var app = builder.Build();
app.Run();

internal class ChatMessage {
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public required string Sender { get; set; }
    public required string Message { get; set; }
}
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : DbContext(options) {
    internal DbSet<ChatMessage> Messages { get; set; }
}

public class DnsService : BackgroundService {
    private readonly DnsServer _server;
    private readonly ILogger<DnsService> _logger;
    private readonly IServiceProvider _serviceProvider;

    public DnsService(ILogger<DnsService> logger, IServiceProvider serviceProvider) {
        _logger = logger;
        _serviceProvider = serviceProvider; 
        _server = new DnsServer();
        _server.QueryReceived += OnQueryReceived;
    }

    protected override async Task ExecuteAsync(CancellationToken ct) {
        _server.Start();
        _logger.LogInformation("DNS server started on port 53");

        try {
            await Task.Delay(Timeout.Infinite, ct);
        }
        finally {
            _server.Stop();
        }
    }

    private async Task OnQueryReceived(object sender, QueryReceivedEventArgs e) {
        try {
            var query = e.Query as DnsMessage;
            var response = query.CreateResponseInstance();
            e.Response = response;

            if (query.Questions.Count == 1 && query.Questions[0].RecordType == RecordType.Txt) {
                var domain = query.Questions[0].Name;
                string[] questionParts = domain.ToString().Split('@');
                if (questionParts.Length != 3) {
                    response.ReturnCode = ReturnCode.FormatError;
                    return;
                }

                using var scope = _serviceProvider.CreateScope();
                using var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

                string id = questionParts[0];
                string? sResponse;
                switch (questionParts[1]) {
                    case "r": // Get next message
                        long timestamp = long.Parse(questionParts[2].Trim('.'));
                        var msg = db.Messages.Where(m => m.Timestamp.Ticks > timestamp)
                                                .OrderBy(m => m.Timestamp).FirstOrDefault();
                        if (msg is null) sResponse = $"{timestamp}#";
                        else sResponse = $"{msg.Timestamp.Ticks}#<{msg.Sender}> {msg.Message}";
                        break;
                    case "n": // New Message
                        await db.Messages.AddAsync(new ChatMessage {
                            Sender = questionParts[0],
                            Message = questionParts[2]
                        });
                        await db.SaveChangesAsync();
                        sResponse = "Success";
                        break;
                    case "l": // Get last timestamp
                        msg = db.Messages.OrderByDescending(m => m.Timestamp).FirstOrDefault();
                        sResponse = $"{msg?.Timestamp.Ticks ?? 0}#";
                        break;
                    default:
                        response.ReturnCode = ReturnCode.FormatError;
                        return;
                }

                response.ReturnCode = ReturnCode.NoError;
                response.AnswerRecords.Add(new TxtRecord(query.Questions[0].Name, 5, sResponse));
            }
            else {
                response.ReturnCode = ReturnCode.ServerFailure;
            }
        }
        catch (Exception ex) {
            _logger.LogError(ex, "Error processing DNS query");
            //e.Response = e.Query.CreateResponseInstance();
            e.Response.ReturnCode = ReturnCode.ServerFailure;
        }
    }

    private string ExtractPrompt(string domain) {
        var parts = domain.Split('.');
        return parts.Length > 0 ? parts[0].Replace('-', ' ') : "";
    }

    public override void Dispose() {
        _server?.Stop();
        base.Dispose();
    }
}
