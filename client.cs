#:package ARSoft.Tools.Net@3.6.1
#:package Spectre.Console@0.50.0

using ARSoft.Tools.Net;
using ARSoft.Tools.Net.Dns;
using Spectre.Console;
using System.Net;

var name = AnsiConsole.Ask<string>("Enter your [green]name[/]:");
var lastTimestamp = (await QueryDns(name, Tasks.GetLastTimestamp)).Trim('#');

// Background polling task
var pollingTask = Task.Run(async () => {
    while (true) {
        try {
            var result = await QueryDns(name, Tasks.GetNewMessage, lastTimestamp);
            if (!string.IsNullOrEmpty(result)) {
                var parts = result.Split('#', 2);
                lastTimestamp = parts[0];
                if (!string.IsNullOrWhiteSpace(parts[1])) {
                    var messageParts = parts[1].Split(' ', 2);
                    AnsiConsole.Markup($"\r[blue]{messageParts[0]}[/] {messageParts[1]}              ");
                    AnsiConsole.WriteLine(); // Move to next line after message
                    AnsiConsole.Write("Enter message (or 'quit'): ");
                }
            }
        }
        catch (Exception ex) {
            AnsiConsole.MarkupLine($"[red]Polling error:[/] {ex.Message}");
        }

        await Task.Delay(1000);
    }
});

// Interactive message loop
while (true) {
    var message = AnsiConsole.Ask<string>("Enter message (or 'quit'):");

    if (message.ToLower() == "quit")
        break;

    if (message.Length > 200) { // DNS length limit
        AnsiConsole.MarkupLine("[red]Message too long[/]");
        continue;
    }

    try {
        var result = await QueryDns(name, Tasks.SendMessage, message);

        if (result?.Contains("Success") == true)
            AnsiConsole.MarkupLine("[green]Message sent![/]");
        else
            AnsiConsole.MarkupLine($"[yellow]Response:[/] {result}");
    }
    catch (Exception ex) {
        AnsiConsole.MarkupLine($"[red]Send error:[/] {ex.Message}");
    }
}


static async Task<string?> QueryDns(string user, Tasks task, string? message = "") {
    string domain = $"{user}@{TaskToChar(task)}@{message ?? ""}";

    var client = new DnsClient(IPAddress.Loopback, 5000);
    var response = await client.ResolveAsync(DomainName.Parse(domain), RecordType.Txt);

    var txtRecord = response.AnswerRecords.OfType<TxtRecord>().FirstOrDefault();
    return txtRecord?.TextData;
}

static char TaskToChar(Tasks task) => task switch {
    Tasks.GetLastTimestamp => 'l',
    Tasks.GetNewMessage => 'r',
    Tasks.SendMessage => 'n',
    _ => throw new NotImplementedException($"Unknown task: {task}"),
};

enum Tasks {
    GetLastTimestamp,
    GetNewMessage,
    SendMessage
}