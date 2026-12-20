namespace AxisCAD.Desktop.Tests;

/// <summary>D-055: what one input announces to a screen reader.</summary>
public sealed class AnnouncementQueueTests
{
    [Fact]
    public void Messages_from_one_input_are_read_as_one_announcement()
    {
        var queue = new AnnouncementQueue();
        Assert.True(queue.Add("Line created"));
        Assert.False(queue.Add("Specify next point or [Undo]:"));

        var announcement = queue.Flush();

        Assert.Equal(new Announcement("Line created. Specify next point or [Undo]:", false), announcement);
        Assert.True(queue.IsEmpty);
        Assert.Null(queue.Flush());
    }

    [Fact]
    public void An_error_makes_the_announcement_assertive_and_the_next_batch_starts_polite()
    {
        var queue = new AnnouncementQueue();
        queue.Add("'abc' is not a point", urgent: true);
        queue.Add("Specify first point:");

        Assert.Equal(new Announcement("'abc' is not a point. Specify first point:", true), queue.Flush());

        queue.Add("Grid off");
        Assert.Equal(new Announcement("Grid off.", false), queue.Flush());
    }

    [Fact]
    public void Repeats_and_blank_messages_are_dropped()
    {
        var queue = new AnnouncementQueue();
        Assert.False(queue.Add("  "));
        Assert.False(queue.Add(null));
        Assert.True(queue.Add("Saved plan.axcad."));
        queue.Add(" Saved plan.axcad. ");

        Assert.Equal("Saved plan.axcad.", queue.Flush()?.Text);
    }

    [Fact]
    public void A_bare_count_is_dropped_when_the_selection_is_described()
    {
        var queue = new AnnouncementQueue();
        queue.Add("4 selected: Line 2, Circle 1, Polyline 1.");
        queue.Add("4 objects selected.");
        Assert.Equal("4 selected: Line 2, Circle 1, Polyline 1.", queue.Flush()?.Text);

        queue.Add("1 object selected.");
        queue.Add("Selected: Circle, layer 0. Radius 8.");
        Assert.Equal("Selected: Circle, layer 0. Radius 8.", queue.Flush()?.Text);

        queue.Add("4 objects selected."); // alone it stays: nothing else says it
        Assert.Equal("4 objects selected.", queue.Flush()?.Text);
    }
}
