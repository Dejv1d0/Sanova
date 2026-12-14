using Plugin.Maui.Audio;
using Sanova.Models;
using System.Collections.ObjectModel;
using System.Text.Json;

namespace Sanova.Pages;

public partial class MainPage : ContentPage
{
    private ObservableCollection<SongModel> _songs = new();

    // Plik JSON, w którym zapamiętujemy listę piosenek między uruchomieniami.
    private readonly string _songsFilePath =
        System.IO.Path.Combine(FileSystem.AppDataDirectory, "songs.json");

    // Folder, do którego kopiujemy dodane pliki mp3 (żeby nie zniknęły).
    private readonly string _musicFolder =
        System.IO.Path.Combine(FileSystem.AppDataDirectory, "music");

    private readonly IAudioManager _audioManager; // uzywamy gotowego managera
    private IAudioPlayer? _player;                // aktualny odtwarzacz
    private Stream? _currentStream;               // otwarty plik, z którego gra odtwarzacz
    private int _currentSongIndex = -1;           // numer grającej piosenki (-1 = żadna)

    public MainPage()
    {
        InitializeComponent();
        SongsCollectionView.ItemsSource = _songs;
        _audioManager = AudioManager.Current; // Singleton - jedna wspólna instancja menedżera audio

        Directory.CreateDirectory(_musicFolder); // jeśli folder już jest, nic się nie stanie
        _ = LoadSongsAsync();
    }

    private async void Add_Button_Clicked(object sender, EventArgs e)
    {
        try
        {
            // Otwieramy systemowe okno wyboru plików (można zaznaczyć kilka naraz)
            var result = await FilePicker.PickMultipleAsync(new PickOptions
            {
                PickerTitle = "Wybierz pliki muzyczne",
                FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
                    {
                        { DevicePlatform.WinUI, new[] { ".mp3", ".wav", ".flac" } },
                        { DevicePlatform.Android, new[] { "audio/*" } },
                        { DevicePlatform.iOS, new[] { "public.audio" } }
                    })
            });

            if (result == null) return; // użytkownik anulował wybór

            foreach (var file in result)
            {
                // Kopiujemy plik do folderu aplikacji - mamy pewność, że będzie dostępny
                string newPath = System.IO.Path.Combine(_musicFolder, file.FileName);

                // Jeśli taka piosenka już jest na liście, pomijamy ją
                if (_songs.Any(s => s.Path == newPath)) continue;

                using (var source = await file.OpenReadAsync())
                using (var destination = File.Create(newPath))
                {
                    await source.CopyToAsync(destination);
                }

                _songs.Add(new SongModel
                {
                    Title = System.IO.Path.GetFileNameWithoutExtension(file.FileName),
                    Path = newPath
                });
            }

            await SaveSongsAsync();
        }
        catch (Exception ex)
        {
            await DisplayAlert("Błąd", $"Nie udało się wybrać plików: {ex.Message}", "OK");
        }
    }

    // ---------- ZAPIS I ODCZYT LISTY ----------

    private async Task SaveSongsAsync()
    {
        try
        {
            var json = JsonSerializer.Serialize(_songs); // lista -> tekst JSON
            await File.WriteAllTextAsync(_songsFilePath, json);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Błąd zapisu piosenek: {ex.Message}");
        }
    }

    private async Task LoadSongsAsync()
    {
        try
        {
            if (!File.Exists(_songsFilePath)) return;

            var json = await File.ReadAllTextAsync(_songsFilePath);
            var loadedSongs = JsonSerializer.Deserialize<List<SongModel>>(json); // tekst JSON -> lista

            if (loadedSongs == null) return;

            _songs.Clear();
            foreach (var song in loadedSongs)
            {
                // Dodajemy tylko te piosenki, których plik nadal istnieje
                if (File.Exists(song.Path))
                    _songs.Add(song);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Błąd odczytu piosenek: {ex.Message}");
        }
    }

    // ---------- ODTWARZANIE ----------

    // Zatrzymuje i sprząta stary odtwarzacz oraz zamyka plik.
    private void StopAndCleanup()
    {
        if (_player != null)
        {
            _player.PlaybackEnded -= Player_PlaybackEnded; // odpinamy zdarzenie
            _player.Stop();
            _player.Dispose();
            _player = null;
        }

        // Plik zamykamy DOPIERO TERAZ, gdy odtwarzacz już go nie potrzebuje
        _currentStream?.Dispose();
        _currentStream = null;
    }

    private async Task PlaySong(SongModel song)
    {
        try
        {
            StopAndCleanup(); // najpierw usuwamy poprzedni odtwarzacz

            // Otwieramy plik. NIE używamy "using" - strumień musi zostać otwarty, dopóki gra muzyka
            _currentStream = File.OpenRead(song.Path);

            _player = _audioManager.CreatePlayer(_currentStream);
            _player.PlaybackEnded += Player_PlaybackEnded; // reakcja na koniec utworu
            _player.Play();

            CurrentSongLabel.Text = song.Title; // pokazujemy tytuł na ekranie
        }
        catch (Exception ex)
        {
            await DisplayAlert("Błąd", $"Nie można odtworzyć piosenki: {ex.Message}", "OK");
        }
    }

    // Wywoływane automatycznie, gdy piosenka się skończy -> gramy następną.
    private void Player_PlaybackEnded(object? sender, EventArgs e)
    {
        // Zdarzenie może przyjść z innego wątku, a ekranem wolno sterować tylko z głównego
        MainThread.BeginInvokeOnMainThread(async () => await PlayNextAsync());
    }

    private async Task PlayNextAsync()
    {
        if (_songs.Count == 0) return;

        // Operator % sprawia, że po ostatniej piosence wracamy do pierwszej
        _currentSongIndex = (_currentSongIndex + 1) % _songs.Count;
        await PlaySong(_songs[_currentSongIndex]);
    }

    // ---------- PRZYCISKI ----------

    private async void PrevButton_Clicked(object sender, EventArgs e)
    {
        if (_songs.Count == 0) return;

        // "+ _songs.Count" zapobiega ujemnemu indeksowi przy cofaniu z 0
        _currentSongIndex = (_currentSongIndex - 1 + _songs.Count) % _songs.Count;
        await PlaySong(_songs[_currentSongIndex]);
    }

    private async void PlayButton_Clicked(object sender, EventArgs e)
    {
        // Jeśli piosenka jest zatrzymana (Pause) - po prostu wznawiamy
        if (_player != null && !_player.IsPlaying)
        {
            _player.Play();
            return;
        }

        // Jeśli już gra, nic nie robimy
        if (_player != null && _player.IsPlaying) return;

        // Nic jeszcze nie grało - zaczynamy od pierwszej piosenki
        if (_currentSongIndex == -1 && _songs.Count > 0)
            _currentSongIndex = 0;

        if (_currentSongIndex >= 0 && _currentSongIndex < _songs.Count)
            await PlaySong(_songs[_currentSongIndex]);
    }

    private void PauseButton_Clicked(object sender, EventArgs e)
    {
        if (_player == null) return;

        if (_player.IsPlaying)
            _player.Pause();
        else
            _player.Play(); // drugi klik wznawia
    }

    private async void NextButton_Clicked(object sender, EventArgs e)
    {
        await PlayNextAsync();
    }

    // Kliknięcie piosenki na liście -> odtwarzamy ją
    private async void SongsCollectionView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is SongModel selected)
        {
            _currentSongIndex = _songs.IndexOf(selected);
            await PlaySong(selected);
        }
    }

    // Gdy strona znika, zwalniamy odtwarzacz i plik
    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        StopAndCleanup();
    }
}
