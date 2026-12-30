using System;
using System.Globalization;
using Avalonia.Data.Converters;
using LANCommander.Launcher.Settings.Enums;

namespace LANCommander.Launcher.Converters;

/// <summary>Gives a sort option the short name the Sort lists show: Title, Released, Updated …</summary>
public class SortByLabelConverter : IValueConverter
{
    public static readonly SortByLabelConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            SortBy.Title          => "Title",
            SortBy.DateReleased   => "Released",
            SortBy.DateAdded      => "Added",
            SortBy.DateUpdated    => "Updated",
            SortBy.RecentActivity => "Last played",
            SortBy.MostPlayed     => "Most played",
            SortBy.Size           => "Size",
            _                     => value?.ToString()
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
