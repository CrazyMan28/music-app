using MusicApp.Presentation.Shell;

namespace MusicApp.Presentation.Tests.Shell;

public sealed class WindowPlacementTests : IDisposable
{
    private static readonly ScreenRect Primary = new(0, 0, 1920, 1040);   // taskbar at the bottom
    private static readonly ScreenRect Right = new(1920, 0, 1280, 1024);
    private readonly string _dir = Directory.CreateTempSubdirectory("musicapp-placement-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void First_time_it_sits_in_the_bottom_right_corner_of_the_main_screen()
    {
        var rect = WindowPlacement.Place(null, 360, 120, [Primary, Right], margin: 24);
        Assert.Equal(new ScreenRect(1920 - 360 - 24, 1040 - 120 - 24, 360, 120), rect);
    }

    [Fact]
    public void Goes_back_where_the_user_left_it()
    {
        var rect = WindowPlacement.Place(new ScreenPoint(2100, 300), 360, 120, [Primary, Right], margin: 24);
        Assert.Equal(new ScreenRect(2100, 300, 360, 120), rect);
    }

    [Fact]
    public void Is_pulled_back_inside_the_screen_it_overhangs()
    {
        var rect = WindowPlacement.Place(new ScreenPoint(1800, 1000), 360, 120, [Primary], margin: 24);
        Assert.Equal(new ScreenRect(1920 - 360, 1040 - 120, 360, 120), rect);
    }

    [Fact]
    public void A_position_on_a_screen_that_is_gone_falls_back_to_the_corner()
    {
        var rect = WindowPlacement.Place(new ScreenPoint(2500, 400), 360, 120, [Primary], margin: 24);
        Assert.Equal(new ScreenRect(1920 - 360 - 24, 1040 - 120 - 24, 360, 120), rect);
    }

    [Fact]
    public void Never_bigger_than_the_screen()
    {
        var tiny = new ScreenRect(0, 0, 300, 100);
        var rect = WindowPlacement.Place(null, 360, 120, [tiny], margin: 24);
        Assert.Equal(new ScreenRect(0, 0, 300, 100), rect);
    }

    [Fact]
    public void No_screens_known_keeps_the_saved_point()
    {
        Assert.Equal(new ScreenRect(5, 6, 360, 120), WindowPlacement.Place(new ScreenPoint(5, 6), 360, 120, [], margin: 24));
        Assert.Equal(new ScreenRect(0, 0, 360, 120), WindowPlacement.Place(null, 360, 120, [], margin: 24));
    }

    [Fact]
    public void The_store_remembers_a_position()
    {
        var file = Path.Combine(_dir, "mini-player.json");
        var store = new WindowPositionStore(file);
        Assert.Null(store.Load());

        store.Save(new ScreenPoint(-1200, 340)); // a screen to the left has negative coordinates
        Assert.Equal(new ScreenPoint(-1200, 340), new WindowPositionStore(file).Load());
    }

    [Fact]
    public void A_damaged_file_is_ignored()
    {
        var file = Path.Combine(_dir, "mini-player.json");
        File.WriteAllText(file, "{ not json");
        Assert.Null(new WindowPositionStore(file).Load());
    }

    [Fact]
    public void Saving_into_a_missing_folder_creates_it()
    {
        var file = Path.Combine(_dir, "sub", "mini-player.json");
        new WindowPositionStore(file).Save(new ScreenPoint(1, 2));
        Assert.Equal(new ScreenPoint(1, 2), new WindowPositionStore(file).Load());
    }
}
