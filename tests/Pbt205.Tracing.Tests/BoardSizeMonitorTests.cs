namespace Pbt205.Tracing.Tests;

public sealed class BoardSizeMonitorTests
{
    [Fact]
    public void Matching_board_sizes_produce_no_warning()
    {
        var monitor = new BoardSizeMonitor();

        Assert.Null(monitor.Check(Guid.NewGuid(), "Alice", 10));
        Assert.Null(monitor.Check(Guid.NewGuid(), "Bob", 10));
    }

    [Fact]
    public void Mismatch_warning_identifies_person_and_both_sizes()
    {
        var monitor = new BoardSizeMonitor();
        monitor.Check(Guid.NewGuid(), "Alice", 10);

        string? warning = monitor.Check(Guid.NewGuid(), "Bob", 20);

        Assert.NotNull(warning);
        Assert.Contains("Bob", warning);
        Assert.Contains("expected 10", warning);
        Assert.Contains("received 20", warning);
    }

    [Fact]
    public void Repeated_mismatch_warns_only_once_per_client()
    {
        var monitor = new BoardSizeMonitor();
        Guid bob = Guid.NewGuid();
        monitor.Check(Guid.NewGuid(), "Alice", 10);

        Assert.NotNull(monitor.Check(bob, "Bob", 20));
        Assert.Null(monitor.Check(bob, "Bob", 20));
        Assert.Null(monitor.Check(bob, "Bob", 30));
    }

    [Fact]
    public void Different_clients_with_same_name_each_receive_a_warning()
    {
        var monitor = new BoardSizeMonitor();
        monitor.Check(Guid.NewGuid(), "Alice", 10);

        Assert.NotNull(monitor.Check(Guid.NewGuid(), "Bob", 20));
        Assert.NotNull(monitor.Check(Guid.NewGuid(), "Bob", 20));
    }

    [Fact]
    public void Unknown_size_does_not_establish_expected_size()
    {
        var monitor = new BoardSizeMonitor();

        Assert.Null(monitor.Check(Guid.NewGuid(), "Legacy", 0));
        Assert.Null(monitor.Check(Guid.NewGuid(), "Alice", 20));
        Assert.Null(monitor.Check(Guid.NewGuid(), "Bob", 20));
        Assert.NotNull(monitor.Check(Guid.NewGuid(), "Chris", 10));
    }

    [Fact]
    public void Unknown_size_does_not_use_up_a_clients_warning()
    {
        var monitor = new BoardSizeMonitor();
        Guid bob = Guid.NewGuid();
        monitor.Check(Guid.NewGuid(), "Alice", 10);

        Assert.Null(monitor.Check(bob, "Bob", 0));
        Assert.NotNull(monitor.Check(bob, "Bob", 20));
    }

    [Fact]
    public void A_mismatch_does_not_change_the_expected_size()
    {
        var monitor = new BoardSizeMonitor();
        monitor.Check(Guid.NewGuid(), "Alice", 10);
        monitor.Check(Guid.NewGuid(), "Bob", 20);

        Assert.Null(monitor.Check(Guid.NewGuid(), "Chris", 10));
        Assert.NotNull(monitor.Check(Guid.NewGuid(), "Dana", 20));
    }
}