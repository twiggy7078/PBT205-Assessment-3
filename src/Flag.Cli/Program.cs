// Task 3 extension (FR-04): marks a person as infected.
//
// Usage: flag <endpoint> <person-id> [--by <name>]
//
// Publishes one InfectionFlag to the "infection" topic and exits. The tracker then sends an
// exposure alert to everyone in that person's contact history (FR-05), and the tracing window
// rings the person red. See docs/message-contracts.md, "Infection (FR-04)".
//
// Use the name the tracker shows. If two people started as "Jane", the second is "Jane-2".
//
// Exit codes: 0 sent, 1 bad arguments or no login, 2 could not reach RabbitMQ.

using Pbt205.Messaging;
using Pbt205.Tracing;

if (FlagCommand.IsHelpRequest(args))
{
    PrintUsage();
    return 0;
}

// The argument rules live in FlagCommand so they can be unit tested.
// If --by is not given, the person's login name is recorded as who flagged.
if (!FlagCommand.TryParse(args, Environment.UserName, out FlagOptions? options, out string argumentError))
{
    Console.Error.WriteLine(argumentError);
    PrintUsage();
    return 1;
}

if (!BrokerEndpoint.TryParse(options.EndpointText, out BrokerEndpoint? endpoint, out string endpointError))
{
    Console.Error.WriteLine(endpointError);
    return 1;
}

// Login comes from PBT205_RABBITMQ_USER / PBT205_RABBITMQ_PASSWORD, or is asked for.
BrokerCredentials? credentials = BrokerCredentials.FromEnvironmentOrPrompt();
if (credentials is null)
{
    Console.Error.WriteLine("No RabbitMQ login provided.");
    return 1;
}

try
{
    await using MessageBus bus = await MessageBus.ConnectAsync(endpoint, credentials, $"flag: {options.Person}");
    Console.WriteLine($"Connected to RabbitMQ at {endpoint}.");

    // A new flagId every run, so each flag's alerts can be traced back to it.
    InfectionFlag flag = FlagCommand.CreateFlag(options, Guid.NewGuid(), DateTimeOffset.UtcNow);
    await bus.PublishAsync(Topics.Infection, FlagCommand.RoutingKeyFor(flag), flag);

    string by = string.IsNullOrWhiteSpace(flag.FlaggedBy) ? string.Empty : $" by {flag.FlaggedBy}";
    Console.WriteLine($"Flagged '{flag.Person}' as infected{by} (flag {flag.FlagId}).");
    Console.WriteLine("The tracker will alert their contacts. Check the tracker console for the result.");
    return 0;
}
catch (MessageBusException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

static void PrintUsage()
{
    Console.WriteLine(FlagCommand.Usage);
    Console.WriteLine("  <endpoint>   RabbitMQ address, for example 5672 or 100.74.122.113:5672");
    Console.WriteLine("  <person-id>  the name shown by the tracker (for example Jane-2)");
    Console.WriteLine("  --by <name>  who is flagging (defaults to your login name)");
}
