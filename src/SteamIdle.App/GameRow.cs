using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using SteamIdle.Core;

namespace SteamIdle.App;

/// <summary>Una fila de la tabla de juegos.</summary>
public sealed class GameRow(GameInfo game) : INotifyPropertyChanged
{
    int minutes = game.MinutesPlayed;
    int cards = game.CardsRemaining;
    bool isChecked;
    bool isRunning;

    public uint AppId { get; } = game.AppId;
    public string Name { get; } = game.Name;
    public string? IconUrl { get; } = game.IconUrl;

    public int Minutes
    {
        get => minutes;
        set { if (Set(ref minutes, value)) OnChanged(nameof(HoursText)); }
    }

    public string HoursText
    {
        get
        {
            var h = minutes / 60.0;
            return (h < 10 ? h.ToString("0.#", CultureInfo.CurrentCulture) : h.ToString("N0", CultureInfo.CurrentCulture)) + " h";
        }
    }

    public int Cards
    {
        get => cards;
        set => Set(ref cards, value);
    }

    public bool IsChecked
    {
        get => isChecked;
        set => Set(ref isChecked, value);
    }

    public bool IsRunning
    {
        get => isRunning;
        set { if (Set(ref isRunning, value)) OnChanged(nameof(StatusText)); }
    }

    public string StatusText => Loc.T(isRunning ? "Game_Running" : "Game_Stopped");

    public void Update(GameInfo g)
    {
        Minutes = g.MinutesPlayed;
        Cards = g.CardsRemaining;
    }

    /// <summary>Vuelve a pedir los textos que dependen del idioma.</summary>
    public void RefreshTexts()
    {
        OnChanged(nameof(StatusText));
        OnChanged(nameof(HoursText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnChanged(name);
        return true;
    }

    void OnChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
