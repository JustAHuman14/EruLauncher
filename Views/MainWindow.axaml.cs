using System.IO;
using System.Diagnostics;
using Avalonia.Interactivity;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia.Controls;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.ProcessBuilder;
using CmlLib.Core.VersionMetadata;
using SukiUI.Controls;

namespace EruLauncher.Views;

public partial class MainWindow : SukiWindow
{
    private readonly MinecraftPath _path = new();
    private readonly MinecraftLauncher _launcher;
    private Process _process;
    private ProcessWrapper _processWrapper;
    private readonly EventHandler<ByteProgress>? _byteProgress;
    private readonly EventHandler<string>? _outputReceived;
    private MLaunchOption _launchOption = new();
    private string _selectedVersion = "";
    private JsonObject _jsonObject = new();
    private readonly List<string> _versions = [];
    private readonly string _cacheDirectory;
    private readonly string _cacheFile;

    public MainWindow()
    {
        InitializeComponent();
        _cacheDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".cache", "EruLauncher");
        _cacheFile = Path.Combine(_cacheDirectory, "user-cache.json");
        _process = new();
        _processWrapper = new(_process);
        _byteProgress = (_, progress) => LaunchButton.Content = $"Installing... {(int)(progress.ToRatio() * 100)}%";
        _outputReceived = (_, _) => LaunchButton.Content = "Starting...";
        _launcher = new(_path);
        _processWrapper.OutputReceived += _outputReceived;
        _launcher.ByteProgressChanged += _byteProgress;
        Opened += async (_, _) =>
        {
            Username.IsEnabled = false;
            McVersion.IsEnabled = false;
            ModLoader.IsEnabled = false;
            VersionMetadataCollection versions = await _launcher.GetAllVersionsAsync();
            if (!File.Exists(_cacheFile))
                _jsonObject = new()
                {
                    ["Username"] = "",
                    ["CurrentVersion"] = versions.LatestReleaseName,
                    ["ModLoader"] = "Vanilla"
                };
            else
            {
                string jsonString = await File.ReadAllTextAsync(_cacheFile);
                _jsonObject = JsonNode.Parse(jsonString)!.AsObject();

                _jsonObject["CurrentVersion"] = string.IsNullOrEmpty(_jsonObject["CurrentVersion"]?.ToString())
                    ? versions.LatestReleaseName
                    : _jsonObject["CurrentVersion"];

                _jsonObject["ModLoader"] = string.IsNullOrEmpty(_jsonObject["ModLoader"]?.ToString())
                    ? "Vanilla"
                    : _jsonObject["ModLoader"];
            }


            foreach (IVersionMetadata version in versions)
            {
                if (version.Type is "old_beta") break;
                _versions.Add(version.Name);
            }

            Username.Text = _jsonObject["Username"]?.ToString();
            Username.IsEnabled = true;
            McVersion.ItemsSource = _versions;
            McVersion.SelectedItem = _jsonObject["CurrentVersion"]?.ToString();
            McVersion.IsEnabled = true;
            ModLoader.ItemsSource = new List<string>
                { "Vanilla", "Forge", "NeoForge", "Fabric", "Quilt", "LiteLoader" };
            ModLoader.SelectedItem = _jsonObject["ModLoader"]?.ToString();
            ModLoader.IsEnabled = true;
        };

        Closing += (_, _) =>
        {
            _jsonObject = new()
            {
                ["Username"] = Username.Text ?? "",
                ["CurrentVersion"] = _selectedVersion,
                ["ModLoader"] = ModLoader.SelectedItem?.ToString()
            };

            SaveCache();
        };
    }

    private async void SaveCache()
    {
        try
        {
            string jsonString = _jsonObject.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true
            });


            if (!Directory.Exists(_cacheDirectory))
                Directory.CreateDirectory(_cacheDirectory);

            await File.WriteAllTextAsync(_cacheFile, jsonString);
        }
        catch (Exception)
        {
            //
        }
    }

    private void ShowDialog(string content, string title = "", bool dismissOnBackgroundClick = true)
    {
        DialogHost.Manager.TryShowDialog(new SukiDialog()
        {
            Title = title,
            Content = content,
            CanDismissWithBackgroundClick = dismissOnBackgroundClick,
            FontSize = 20
        });
    }

    private async void OnClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (string.IsNullOrEmpty(Username.Text))
            {
                ShowDialog("Enter A Username!");
                return;
            }

            if (McVersion.SelectedItem == null)
            {
                ShowDialog("Select A Valid Minecraft Version!");
                return;
            }

            if (!(Username.Text?.Length >= 3 & Username.Text?.Length <= 16))
            {
                ShowDialog("Username must be more than 2 characters and less than 16 characters long!");
                return;
            }

            if (LaunchButton.Content == null || Username.Text == null) return;

            _jsonObject["Username"] = Username.Text;
            SaveCache();

            _launchOption = new()
            {
                MaximumRamMb = 4096,
                Session = MSession.CreateOfflineSession(Username.Text),
                GameLauncherName = "EruLauncher",
                GameLauncherVersion = "0"
            };

            _selectedVersion = McVersion.SelectedItem?.ToString()!;

            switch (LaunchButton.Content.ToString())
            {
                case "Quit":
                    ConfigLaunchButton("Quitting...", false);
                    _processWrapper.Process.Kill();
                    ConfigLaunchButton("Play");
                    break;
                default:
                    // Installing again to make sure the files are complete
                    await InstallAndPlay();
                    break;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.Message);
        }
    }

    private void ConfigLaunchButton(string content, bool isEnabled = true)
    {
        LaunchButton.Content = content;
        LaunchButton.IsEnabled = isEnabled;
    }

    private void OnVersionChanged(object? sender, SelectionChangedEventArgs e)
    {
        _selectedVersion = McVersion.SelectedItem?.ToString()!;
        ConfigLaunchButton(File.Exists(_path.GetVersionJarPath(_selectedVersion)) ? "Play" : "Install & Play");
        _jsonObject["CurrentVersion"] = _selectedVersion;
        SaveCache();
    }


    private async Task InstallAndPlay()
    {
        if (LaunchButton.Content?.ToString() == "Play")
        {
            _launcher.ByteProgressChanged -= _byteProgress;
            LaunchButton.Content = "Starting...";
        }

        LaunchButton.IsEnabled = false;
        await _launcher.InstallAsync(_selectedVersion);
        _launcher.ByteProgressChanged -= _byteProgress;
        _process = await _launcher.BuildProcessAsync(_selectedVersion, _launchOption);
        _processWrapper = new(_process);
        _processWrapper.StartWithEvents();
        _processWrapper.OutputReceived -= _outputReceived;
        ConfigLaunchButton("Quit");
        await _processWrapper.WaitForExitTaskAsync();
        ConfigLaunchButton("Play");
    }

    private void OnModLoaderChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ModLoader.SelectedItem == null) return;

        _jsonObject["ModLoader"] = ModLoader.SelectedItem.ToString();
        SaveCache();
    }
}
