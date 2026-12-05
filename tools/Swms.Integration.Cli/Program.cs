using System.Text.Json;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using Swms.Integration.Cli;
using Swms.Integration.Contracts;
using Swms.Integration.Reconciliation;

// swms-sync: tool of the SWMS integration bus.
//
//   swms-sync match  [--a crm] [--b inv] [--prefer inv] [--out <dir>] [--enterprise swms]
//       Dry run of the initial reconciliation: reads the snapshots of both systems (stream SNAPSHOT), matches them and
//       writes match-report.html (for review) and match-report.json (input of the apply step). Changes nothing.
//   swms-sync status
//       Streams, consumers and KV bucket of the bus.
//
// Connection: SWMS_NATS_URL (default nats://localhost:4222), SWMS_NATS_USER, SWMS_NATS_PASSWORD.

var command = args.FirstOrDefault() ?? "help";
string Option(string name, string fallback)
{
    var index = Array.IndexOf(args, "--" + name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback;
}

if (command is "help" or "-h" or "--help")
{
    Console.WriteLine("swms-sync match [--a crm] [--b inv] [--prefer inv] [--out <dir>] [--enterprise swms]");
    Console.WriteLine("swms-sync status");
    Console.WriteLine("Connection: SWMS_NATS_URL, SWMS_NATS_USER, SWMS_NATS_PASSWORD");
    return 0;
}

await using var nats = new NatsConnection(new NatsOpts
{
    Url = Environment.GetEnvironmentVariable("SWMS_NATS_URL") ?? "nats://localhost:4222",
    Name = "swms-sync",
    AuthOpts = new NatsAuthOpts
    {
        Username = Environment.GetEnvironmentVariable("SWMS_NATS_USER"),
        Password = Environment.GetEnvironmentVariable("SWMS_NATS_PASSWORD"),
    },
});
await nats.ConnectAsync();
var js = new NatsJSContext(nats);

switch (command)
{
    case "status":
        foreach (var name in new[] { Subjects.EventsStream, Subjects.SnapshotStream, Subjects.DeadLetterStream, "KV_" + Subjects.StateBucket })
        {
            try
            {
                var stream = await js.GetStreamAsync(name);
                var state = stream.Info.State;
                Console.WriteLine($"{name,-10} messages={state.Messages,-7} subjects={state.NumSubjects,-6} bytes={state.Bytes,-10} last={state.LastTs:yyyy-MM-dd HH:mm:ss} replicas={stream.Info.Config.NumReplicas}");
                await foreach (var consumer in js.ListConsumersAsync(name))
                {
                    var info = consumer.Info;
                    Console.WriteLine($"   consumer {info.Name,-20} pending={info.NumPending,-6} ackPending={info.NumAckPending,-4} redelivered={info.NumRedelivered}");
                }
            }
            catch (NatsJSApiException ex) when (ex.Error.Code == 404)
            {
                Console.WriteLine($"{name,-10} missing");
            }
        }
        return 0;

    case "match":
        var systemA = Option("a", "crm");
        var systemB = Option("b", "inv");
        var preferred = Option("prefer", systemB);
        var enterprise = Option("enterprise", Subjects.DefaultEnterprise);
        var output = Option("out", ".");
        var snapshots = await ReadSnapshotsAsync(js, enterprise);
        Console.WriteLine($"{snapshots.Count} snapshots read");
        foreach (var group in snapshots.GroupBy(s => (s.System, s.Type.Name)).OrderBy(g => g.Key))
            Console.WriteLine($"   {group.Key.System,-5} {group.Key.Name,-16} {group.Count()}");
        var report = Matcher.Match(snapshots, systemA, systemB, preferred);
        Directory.CreateDirectory(output);
        var html = Path.Combine(output, "match-report.html");
        var json = Path.Combine(output, "match-report.json");
        await File.WriteAllTextAsync(html, ReportHtml.Render(report));
        await File.WriteAllTextAsync(json, JsonSerializer.Serialize(report, new JsonSerializerOptions(IntegrationJson.Options) { WriteIndented = true }));
        foreach (var line in ReportHtml.Summary(report))
            Console.WriteLine(line);
        Console.WriteLine($"Report: {Path.GetFullPath(html)}");
        Console.WriteLine($"Data:   {Path.GetFullPath(json)}");
        return 0;

    default:
        Console.Error.WriteLine($"Unknown command '{command}' (help: swms-sync help)");
        return 2;
}

static async Task<List<SnapshotEntry>> ReadSnapshotsAsync(INatsJSContext js, string enterprise)
{
    var result = new List<SnapshotEntry>();
    var stream = await js.GetStreamAsync(Subjects.SnapshotStream);
    if (stream.Info.State.Messages == 0)
        return result;
    var consumer = await js.CreateOrderedConsumerAsync(Subjects.SnapshotStream,
        new NatsJSOrderedConsumerOpts { FilterSubjects = [Subjects.AllSnapshots(enterprise)] });
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
    await foreach (var msg in consumer.ConsumeAsync<byte[]>(cancellationToken: timeout.Token))
    {
        if (msg.Data is { Length: > 0 } data
            && SnapshotEntry.From(IntegrationJson.Deserialize<EntityChangeV1>(data)) is { } entry)
            result.Add(entry);
        if (msg.Metadata?.NumPending == 0)
            break;
    }
    return result;
}
