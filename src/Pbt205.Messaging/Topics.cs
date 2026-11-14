namespace Pbt205.Messaging;

/// <summary>
/// Names of the "topics" from the assessment brief. Each one is a RabbitMQ topic exchange.
/// Keeping them in one place means every app agrees on the spelling.
/// </summary>
public static class Topics
{
    // Task 1: chat. The routing key is the room name, e.g. "general".
    public const string Room = "room";

    // Task 2: trading. The routing key is the stock symbol, e.g. "XYZ".
    public const string Orders = "orders";
    public const string Trades = "trades";

    // Beyond the brief: the exchange publishes the state of the order book so a GUI can show
    // orders that are still waiting. Routing key is the stock symbol.
    public const string Book = "book";

    // Task 3: contact tracing.
    public const string Position = "position";
    public const string Query = "query";
    public const string QueryResponse = "query-response";

    // Task 3 extension (contracts v2, Assessment 3). See docs/message-contracts.md.
    // presence: Joined, Heartbeat and Left from person, Removed from tracker. Routing key is the person id.
    public const string Presence = "presence";

    // infection: the flag command marks a person as infected. Routing key is the flagged person.
    public const string Infection = "infection";

    // alert: the tracker's exposure alerts. Routing key is the alerted person's client id.
    public const string Alert = "alert";
}
