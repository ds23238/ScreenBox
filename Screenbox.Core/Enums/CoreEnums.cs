namespace Screenbox.Core.Enums;

public enum MediaPlaybackType
{
    Unknown = 0,
    Music = 1,
    Video = 2,
    Image = 3,
    Playlist = 4
}

public enum MediaPlaybackState
{
    None = 0,
    Opening = 1,
    Buffering = 2,
    Playing = 3,
    Paused = 4
}

public enum MediaPlaybackAutoRepeatMode
{
    None = 0,
    Track = 1,
    List = 2
}

public enum PlayerVisibilityState
{
    Visible = 0,
    Minimal = 1,
    Hidden = 2
}

public enum WindowViewMode
{
    Default = 0,
    Compact = 1,
    FullScreen = 2
}

public enum RecentItemKind
{
    Media = 0,
    Album = 1,
    Artist = 2,
    Playlist = 3,
    Folder = 4
}

public enum NotificationLevel
{
    Information = 0,
    Success = 1,
    Warning = 2,
    Error = 3
}

public enum SongSortOrder
{
    Default = 0,
    Title = 1,
    Artist = 2,
    Album = 3,
    DateAdded = 4,
    Year = 5,
    Duration = 6
}

public enum AlbumSortOrder
{
    Default = 0,
    Name = 1,
    Artist = 2,
    Year = 3,
    DateAdded = 4
}

public enum VideoTransform
{
    None = 0,
    Rotate90 = 1,
    Rotate180 = 2,
    Rotate270 = 3,
    FlipHorizontal = 4,
    FlipVertical = 5
}

public enum AspectRatioMode
{
    Auto = 0,
    Fit = 1,
    Fill = 2,
    Ratio16x9 = 3,
    Ratio4x3 = 4,
    Ratio21x9 = 5,
    Ratio1x1 = 6
}

public enum ThemeOption
{
    System = 0,
    Light = 1,
    Dark = 2
}

public enum NavigationPageKey
{
    Home = 0,
    Music = 1,
    Videos = 2,
    Network = 3,
    Playlists = 4,
    PlayQueue = 5,
    Settings = 6,
    Search = 7,
    AlbumDetails = 8,
    ArtistDetails = 9,
    PlaylistDetails = 10,
    FolderView = 11,
    Player = 12
}

public enum SearchSuggestionType
{
    Song = 0,
    Album = 1,
    Artist = 2,
    Video = 3,
    Playlist = 4
}
