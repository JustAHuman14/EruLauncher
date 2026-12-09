extern alias NeoForgePkg;
using System.IO;
using System.Diagnostics;
using Avalonia.Interactivity;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia.Controls;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.ProcessBuilder;
using CmlLib.Core.VersionMetadata;
using CmlLib.Core.Installer.Forge;
using CmlLib.Core.ModLoaders.FabricMC;
using CmlLib.Core.ModLoaders.QuiltMC;
using NeoForgePkg::CmlLib.Core.Installer.NeoForge.Installers;
using SukiUI.Controls;
using NeoForgeInstallerAlias = NeoForgePkg::CmlLib.Core.Installer.NeoForge.NeoForgeInstaller;

namespace EruLauncher.Views;

public partial class MainWindow : SukiWindow
{
    private readonly MinecraftPath _path = new();
    private readonly MinecraftLauncher _launcher;
    private readonly ForgeInstaller _forgeInstaller;
    private readonly NeoForgeInstallerAlias _neoForgeInstaller;
    private readonly FabricInstaller _fabricInstaller;
    private readonly QuiltInstaller _quiltInstaller;
    private Process _process = new();
    private ProcessWrapper _processWrapper;
    private readonly EventHandler<ByteProgress>? _byteProgress;
    private MLaunchOption _launchOption = new();
    private string _selectedVersion = "";
    private JsonObject _jsonObject = new();
    private readonly List<string> _versions = [];
    private readonly string _cacheDirectory;
    private readonly string _cacheFile;
    private bool _isInstalled;
    private IReadOnlyCollection<string> _fabricSupportedVersions = [];
    private IReadOnlyCollection<string> _quiltSupportedVersions = [];
    private readonly List<string> _forgeSupportedVersions = [];
    private readonly List<string> _neoForgeSupportedVersions = [];
    private VersionMetadataCollection _mcVersions = [];

    public MainWindow()
    {
        InitializeComponent();
        _processWrapper = new(_process);
        _cacheDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".cache", "EruLauncher");
        _cacheFile = Path.Combine(_cacheDirectory, "user-cache.json");
        _byteProgress = (_, progress) => LaunchButton.Content = $"Installing... {(int)(progress.ToRatio() * 100)}%";
        _launcher = new(_path);
        _forgeInstaller = new(_launcher);
        _neoForgeInstaller = new(_launcher);
        _fabricInstaller = new(new HttpClient());
        _quiltInstaller = new(new HttpClient());
        GetSupportedVersions();
        Opened += async (_, _) =>
        {
            Username.IsEnabled = false;
            McVersion.IsEnabled = false;
            ModLoader.IsEnabled = false;
            _mcVersions = await _launcher.GetAllVersionsAsync();
            if (!File.Exists(_cacheFile))
                _jsonObject = new()
                {
                    ["Username"] = "",
                    ["CurrentVersion"] = _mcVersions.LatestReleaseName,
                    ["ModLoader"] = "Vanilla"
                };
            else
            {
                string jsonString = await File.ReadAllTextAsync(_cacheFile);
                _jsonObject = JsonNode.Parse(jsonString)!.AsObject();

                _jsonObject["CurrentVersion"] = string.IsNullOrEmpty(_jsonObject["CurrentVersion"]?.ToString())
                    ? _mcVersions.LatestReleaseName
                    : _jsonObject["CurrentVersion"];

                _jsonObject["ModLoader"] = string.IsNullOrEmpty(_jsonObject["ModLoader"]?.ToString())
                    ? "Vanilla"
                    : _jsonObject["ModLoader"];
            }


            foreach (IVersionMetadata version in _mcVersions)
            {
                if (version.Type is "old_beta" or "old_alpha" or "local") continue;
                _versions.Add(version.Name);
            }

            Username.Text = _jsonObject["Username"]?.ToString();
            Username.IsEnabled = true;
            McVersion.ItemsSource = _versions;
            McVersion.SelectedItem = _jsonObject["CurrentVersion"]?.ToString();
            McVersion.IsEnabled = true;
            ModLoader.ItemsSource = new List<string>
                { "Vanilla", "Forge", "NeoForge", "Fabric", "Quilt" };
            ModLoader.SelectedItem = _jsonObject["ModLoader"]?.ToString();
            ModLoader.IsEnabled = true;
            CheckFileExists(ModLoader.SelectedItem?.ToString()!);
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
            if (McVersion.SelectedItem == null || LaunchButton.Content == null) return;
            if (string.IsNullOrEmpty(Username.Text))
            {
                ShowDialog("Enter A Username!");
                return;
            }

            if (!(Username.Text?.Length >= 3 & Username.Text?.Length <= 16))
            {
                ShowDialog("Username must be more than 2 characters and less than 16 characters long!");
                return;
            }

            _jsonObject["Username"] = Username.Text;
            SaveCache();

            _launchOption = new()
            {
                MaximumRamMb = 4096,
                Session = MSession.CreateOfflineSession(Username.Text!),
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

    private async Task InstallAndPlay()
    {
        try
        {
            if (ModLoader.SelectedItem is not string modLoader) return;
            _launcher.ByteProgressChanged += _byteProgress;
            _isInstalled = false;

            if (LaunchButton.Content?.ToString() == "Play")
            {
                _isInstalled = true;
                _launcher.ByteProgressChanged -= _byteProgress;
                ConfigLaunchButton("Comparing Assets...");
            }

            McVersion.IsEnabled = false;
            ModLoader.IsEnabled = false;
            Username.IsEnabled = false;
            LaunchButton.IsEnabled = false;
            string version = _selectedVersion;

            if (modLoader == "Forge")
            {
                version = await _forgeInstaller.Install(_selectedVersion, new ForgeInstallOptions()
                {
                    ByteProgress = new Progress<ByteProgress>(e =>
                    {
                        ConfigLaunchButton(_isInstalled
                            ? "Comparing Assets..."
                            : $"Installing Forge... {e.ToRatio() * 100}%", false);
                    })
                });
            }
            else if (modLoader == "Fabric")
            {
                ConfigLaunchButton(_isInstalled ? "Comparing Assets..." : "Installing Fabric...", false);
                version = await _fabricInstaller.Install(_selectedVersion, _path);
            }
            else if (modLoader == "Quilt")
            {
                ConfigLaunchButton(_isInstalled ? "Comparing Assets..." : "Installing Quilt...", false);
                version = await _quiltInstaller.Install(_selectedVersion, _path);
            }
            else if (modLoader == "NeoForge")
            {
                ConfigLaunchButton(_isInstalled ? "Comparing Assets..." : "Installing NeoForge...", false);
                version = await _neoForgeInstaller.Install(_selectedVersion, new NeoForgeInstallOptions()
                {
                    ByteProgress = new Progress<ByteProgress>(e =>
                    {
                        ConfigLaunchButton(_isInstalled
                            ? "Comparing Assets..."
                            : $"Installing Forge... {e.ToRatio() * 100}%", false);
                    })
                });
            }

            await _launcher.InstallAsync(version);
            _launcher.ByteProgressChanged -= _byteProgress;
            LaunchButton.Content = "Starting...";
            _process = await _launcher.BuildProcessAsync(version, _launchOption);
            _processWrapper = new(_process);
            _processWrapper.StartWithEvents();
            _processWrapper.OutputReceived += (_, _) => ConfigLaunchButton("Quit");
            await _processWrapper.WaitForExitTaskAsync();
            ConfigLaunchButton("Play");
            McVersion.IsEnabled = true;
            ModLoader.IsEnabled = true;
            Username.IsEnabled = true;
        }
        catch (Exception)
        {
            ShowDialog("An Error Occured!");
            //
            ConfigLaunchButton(_isInstalled ? "Play" : "Install & Play");
            McVersion.IsEnabled = true;
            ModLoader.IsEnabled = true;
            Username.IsEnabled = true;
        }
    }

    private void OnModLoaderChanged(object? sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (ModLoader.SelectedItem is not string modLoader) return;
            if (string.IsNullOrEmpty(_selectedVersion))
                _selectedVersion = _jsonObject["CurrentVersion"]?.ToString()!;

            CheckFileExists(modLoader);
            CheckVersionSupported(modLoader);

            _jsonObject["ModLoader"] = ModLoader.SelectedItem.ToString();
            SaveCache();
        }
        catch (Exception)
        {
            // 
        }
    }

    private void OnVersionChanged(object? sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (ModLoader.SelectedItem is not string modLoader) return;
            _selectedVersion = McVersion.SelectedItem?.ToString()!;

            CheckFileExists(modLoader);
            CheckVersionSupported(modLoader);

            _jsonObject["CurrentVersion"] = _selectedVersion;
            SaveCache();
        }
        catch (Exception)
        {
            // TODO handle exception
        }
    }

    private void CheckSupport(IEnumerable<object> supportedVersions, string modLoader)
    {
        var enumerable = supportedVersions.ToList();
        if (!enumerable.Contains(_selectedVersion) && ModLoader.Items.Contains(modLoader))
            ConfigLaunchButton("Not Supported", false);
        else if (enumerable.Contains(_selectedVersion) && !ModLoader.Items.Contains(modLoader))
            ConfigLaunchButton(_isInstalled ? "Play" : "Install & Play");
    }
    
    private void CheckVersionSupported(string modLoader)
    {
        if (modLoader == "Fabric")
            CheckSupport(_fabricSupportedVersions, modLoader);
        else if (modLoader == "Quilt")
            CheckSupport(_quiltSupportedVersions, modLoader);
        else if (modLoader == "Forge")
            CheckSupport(_forgeSupportedVersions, modLoader);
        else if (modLoader == "NeoForge")
            CheckSupport(_neoForgeSupportedVersions, modLoader);
    }

    private async void GetSupportedVersions()
    {
        try
        {
            _fabricSupportedVersions = await _fabricInstaller.GetSupportedVersionNames();
            _quiltSupportedVersions = await _quiltInstaller.GetSupportedVersionNames();

            foreach (IVersionMetadata mcVersion in _mcVersions)
            {
                if (mcVersion.Type == "snapshot") continue;
                if (mcVersion.Name == "1.7.9") break;

                _forgeSupportedVersions.Add(mcVersion.Name);
            }

            foreach (IVersionMetadata mcVersion in _mcVersions)
            {
                if (mcVersion.Type == "snapshot") continue;
                if (mcVersion.Name == "1.20.1") break;

                _neoForgeSupportedVersions.Add(mcVersion.Name);
            }
        }
        catch (Exception)
        {
            // TODO handle exception
        }
    }

    private void CheckFileExists(string modLoader)
    {
        string loader = modLoader.ToLowerInvariant();
        _isInstalled = Directory.GetDirectories(_path.Versions)
            .Select(Path.GetFileName)
            .Any(folder =>
                !string.IsNullOrEmpty(folder) &&
                folder.Contains(loader, StringComparison.OrdinalIgnoreCase) &&
                folder.Contains(_selectedVersion, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(Path.Combine(_path.Versions, folder, $"{folder}.json")));

        ConfigLaunchButton(_isInstalled ? "Play" : "Install & Play");
    }
}
