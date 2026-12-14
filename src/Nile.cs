using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using CliWrap;
using CliWrap.Buffered;
using CommonPlugin;
using Linguini.Shared.Types.Bundle;
using NileLibraryNS.Models;
using Playnite.Commands;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Models;

namespace NileLibraryNS
{
    public class Nile
    {
        public static string UserAgent =>
            @"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36";

        public static readonly RetryHandler retryHandler = new RetryHandler(new HttpClientHandler());
        public static readonly HttpClient httpClient = new HttpClient(retryHandler);

        public static string ClientExecPath
        {
            get
            {
                var path = InstallationPath;
                return string.IsNullOrEmpty(path) ? string.Empty : path;
            }
        }

        public static bool IsInstalled
        {
            get
            {
                if (string.IsNullOrEmpty(InstallationPath) || !File.Exists(InstallationPath))
                {
                    return false;
                }

                return true;
            }
        }

        public static string InstallationPath
        {
            get
            {
                string[] nileExes = { "nile_windows_x86_64.exe", "nile.exe" };
                string envPath = Environment.GetEnvironmentVariable("PATH")?
                                            .Split(new[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries)
                                            .Where(p => p.IndexOfAny(Path.GetInvalidPathChars()) < 0)
                                            .SelectMany(pathEntry => nileExes.Select(nileExe => Path.Combine(pathEntry.Trim(), nileExe)))
                                            .FirstOrDefault(File.Exists);

                var heroicNileBinary = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Programs\heroic\resources\app.asar.unpacked\build\bin\x64\win32\nile.exe");
                var launcherPath = "";
                if (!string.IsNullOrWhiteSpace(envPath))
                {
                    launcherPath = envPath;
                }
                else if (File.Exists(heroicNileBinary))
                {
                    launcherPath = heroicNileBinary;
                }
                else
                {
                    var pf64 = Environment.GetEnvironmentVariable("ProgramW6432");
                    if (string.IsNullOrEmpty(pf64))
                    {
                        pf64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                    }

                    launcherPath = Path.Combine(pf64, "Nile", "nile_windows_x86_64.exe");
                    if (!File.Exists(launcherPath))
                    {
                        var playniteAPI = API.Instance;
                        if (playniteAPI.ApplicationInfo.IsPortable)
                        {
                            launcherPath = Path.Combine(playniteAPI.Paths.ApplicationPath, "Nile", "nile_windows_x86_64.exe");
                        }
                    }
                }

                var savedSettings = NileLibrary.GetSettings();
                if (savedSettings != null)
                {
                    var savedLauncherPath = savedSettings.SelectedNilePath;
                    var playniteDirectoryVariable = ExpandableVariables.PlayniteDirectory;
                    if (savedLauncherPath != "")
                    {
                        if (savedLauncherPath.Contains(playniteDirectoryVariable))
                        {
                            var playniteAPI = API.Instance;
                            savedLauncherPath = savedLauncherPath.Replace(playniteDirectoryVariable, playniteAPI.Paths.ApplicationPath);
                        }

                        launcherPath = savedLauncherPath;
                    }
                }

                if (!File.Exists(launcherPath))
                {
                    launcherPath = "";
                }

                return launcherPath;
            }
        }

        public static string Icon =>
            Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!, "Resources", @"icon.png");

        public static void StartClient()
        {
            if (!ClientExecPath.IsNullOrEmpty())
            {
                var cmd = new ProcessStartInfo
                {
                    FileName = "cmd",
                    WorkingDirectory = Path.GetDirectoryName(ClientExecPath),
                    Arguments = $"/K \"{ClientExecPath}\" -h"
                };
                ProcessStarterExtensions.StartProcess(cmd, GetDefaultEnvironmentVariables());
            }
        }

        public static GameConfiguration GetGameConfiguration(string gameDir)
        {
            var configFile = Path.Combine(gameDir, GameConfiguration.ConfigFileName);
            if (File.Exists(configFile))
            {
                return Serialization.FromJsonFile<GameConfiguration>(configFile);
            }

            return null;
        }

        public static bool GetGameRequiresClient(GameConfiguration config)
        {
            return !config.Main.ClientId.IsNullOrEmpty() &&
                   config.Main.AuthScopes.HasItems();
        }

        public static string UserInfoPath
        {
            get { return Path.Combine(ConfigPath, "current_user.json"); }
        }

        public static string OldEncryptedTokensPath => Path.Combine(Path.Combine(NileLibrary.Instance.GetPluginUserDataPath(), "tokens_encrypted.json"));

        public static string ConfigPathForEnv
        {
            get
            {
                var pluginDataPath = NileLibrary.Instance.GetPluginUserDataPath();
                var savedSettings = NileLibrary.GetSettings();
                var logger = LogManager.GetLogger();
                if (savedSettings != null)
                {
                    var savedConfigPath = savedSettings.NileConfigPath;
                    if (!savedConfigPath.IsNullOrWhiteSpace())
                    {
                        var playniteDirectoryVariable = ExpandableVariables.PlayniteDirectory;
                        if (savedConfigPath.Contains(playniteDirectoryVariable))
                        {
                            var playniteAPI = API.Instance;
                            savedConfigPath = savedConfigPath.Replace(playniteDirectoryVariable, playniteAPI.Paths.ApplicationPath);
                        }
                        var pluginDataDirVariable = "{PluginDataDir}";
                        if (savedConfigPath.Contains(pluginDataDirVariable))
                        {
                            savedConfigPath = savedConfigPath.Replace(pluginDataDirVariable, pluginDataPath);
                        }
                        try
                        {
                            Directory.CreateDirectory(savedConfigPath);
                            return savedConfigPath;
                        }
                        catch (Exception ex)
                        {
                            logger.Warn(ex, $"Invalid config path at settings: {savedConfigPath}");
                        }
                    }
                }
                var defaultConfigPath = Path.Combine(pluginDataPath, "nile_config");
                var configPath = "";
                var envNileConfigPath = Environment.GetEnvironmentVariable("NILE_CONFIG_PATH");
                if (!envNileConfigPath.IsNullOrWhiteSpace())
                {
                    try
                    {
                        Directory.CreateDirectory(envNileConfigPath);
                        configPath = envNileConfigPath;
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, $"Invalid path in NILE_CONFIG_PATH variable: {envNileConfigPath}");
                    }
                }
                if (configPath.IsNullOrWhiteSpace())
                {
                    var configPaths = new List<string>
                    {
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "heroic", "nile_config"),
                        defaultConfigPath
                    };

                    var loginConfigPath = "";
                    DateTime lastWrite = DateTime.MinValue;
                    DateTime loginLastWrite = DateTime.MinValue;
                    foreach (var singleConfigPath in configPaths)
                    {
                        var installedFile = Path.Combine(singleConfigPath, "nile", "installed.json");
                        var loginFile = Path.Combine(singleConfigPath, "nile", "current_user.json");

                        var installedFileInfo = new FileInfo(installedFile);
                        if (installedFileInfo.Exists && installedFileInfo.LastWriteTime > lastWrite && installedFileInfo.Length > 2)
                        {
                            lastWrite = installedFileInfo.LastWriteTime;
                            configPath = singleConfigPath;
                        }
                        else
                        {
                            var loginFileInfo = new FileInfo(loginFile);
                            if (loginFileInfo.Exists && loginFileInfo.LastWriteTime > loginLastWrite && loginFileInfo.Length > 2)
                            {
                                loginLastWrite = loginFileInfo.LastWriteTime;
                                loginConfigPath = singleConfigPath;
                            }
                        }
                    }
                    if (configPath.IsNullOrWhiteSpace())
                    {
                        configPath = loginConfigPath;
                    }
                    if (configPath.IsNullOrWhiteSpace())
                    {
                        configPath = defaultConfigPath;
                    }
                }

                return configPath;
            }
        }

        public static string ConfigPath
        {
            get
            {
                return Path.Combine(ConfigPathForEnv, "nile");
            }
        }

        public static string GamesInstallationPath
        {
            get
            {
                var installPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games");
                var playniteAPI = API.Instance;
                if (playniteAPI.ApplicationInfo.IsPortable)
                {
                    var playniteDirectoryVariable = ExpandableVariables.PlayniteDirectory;
                    installPath = Path.Combine(playniteDirectoryVariable, "Games");
                }

                var savedSettings = NileLibrary.GetSettings();
                if (savedSettings != null)
                {
                    var savedGamesInstallationPath = savedSettings.GamesInstallationPath;
                    if (savedGamesInstallationPath != "")
                    {
                        installPath = savedGamesInstallationPath;
                    }
                }

                return installPath;
            }
        }

        public static async Task<string> GetLauncherVersion()
        {
            var version = "0";
            if (IsInstalled)
            {
                var versionCmd = await Cli.Wrap(ClientExecPath)
                                          .WithArguments(new[] { "--version" })
                                          .AddCommandToLog()
                                          .WithValidation(CommandResultValidation.None)
                                          .ExecuteBufferedAsync();
                if (!versionCmd.StandardOutput.IsNullOrEmpty())
                {
                    version = Regex.Match(versionCmd.StandardOutput, @"\d+(\.\d+)+").Value;
                }
            }

            return version;
        }

        public static async Task<LauncherVersion> GetVersionInfoContent()
        {
            var newVersionInfoContent = new LauncherVersion();
            var logger = LogManager.GetLogger();
            if (!IsInstalled)
            {
                ShowNotInstalledError();
                return newVersionInfoContent;
            }

            var cacheVersionPath = NileLibrary.Instance.GetCachePath("infocache");
            if (!Directory.Exists(cacheVersionPath))
            {
                Directory.CreateDirectory(cacheVersionPath);
            }

            var cacheVersionFile = Path.Combine(cacheVersionPath, "nileVersion.json");
            string content = null;
            if (File.Exists(cacheVersionFile))
            {
                if (File.GetLastWriteTime(cacheVersionFile) < DateTime.Now.AddDays(-7))
                {
                    File.Delete(cacheVersionFile);
                }
            }

            if (!File.Exists(cacheVersionFile))
            {
                var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/imLinguin/nile/releases/latest");
                request.Headers.Add("User-Agent", UserAgent);
                try
                {
                    using var response = await httpClient.SendAsync(request);
                    response.EnsureSuccessStatusCode();
                    content = await response.Content.ReadAsStringAsync();
                    if (!Directory.Exists(cacheVersionPath))
                    {
                        Directory.CreateDirectory(cacheVersionPath);
                    }

                    File.WriteAllText(cacheVersionFile, content);
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "An error occured during checking for new launcher version");
                }
            }
            else
            {
                content = FileSystem.ReadFileAsStringSafe(cacheVersionFile);
            }

            if (content.IsNullOrWhiteSpace())
            {
                logger.Error("An error occurred while downloading Nile's version info.");
            }
            else if (Serialization.TryFromJson(content, out LauncherVersion versionInfoContent))
            {
                newVersionInfoContent = versionInfoContent;
            }

            return newVersionInfoContent;
        }

        internal static void ClearCache()
        {
            var dataDir = NileLibrary.Instance.GetPluginUserDataPath();
            var cacheDir = Path.Combine(dataDir, "cache");
            if (Directory.Exists(cacheDir))
            {
                Directory.Delete(cacheDir, true);
            }
        }

        public static Dictionary<string, string> GetDefaultEnvironmentVariables()
        {
            Dictionary<string, string> envDict = new()
            {
                { "NILE_CONFIG_PATH", ConfigPathForEnv }
            };
            return envDict;
        }

        public static async Task<string> SyncLibIfNeeded(Game game)
        {
            string gameName = game.Name;
            var logger = LogManager.GetLogger();
            var playniteAPI = API.Instance;
            bool correctSyncJson = false;
            var nileLibSyncJsonPath = Path.Combine(ConfigPath, "library.json");
            var nileLibSyncJson = new List<NileLibraryFile.NileGames>();
            if (File.Exists(nileLibSyncJsonPath))
            {
                var nileLibyncJsonContent = FileSystem.ReadFileAsStringSafe(nileLibSyncJsonPath);
                if (!nileLibyncJsonContent.IsNullOrWhiteSpace() && Serialization.TryFromJson(nileLibyncJsonContent, out nileLibSyncJson))
                {
                    var wantedItem = nileLibSyncJson.FirstOrDefault(i => i.product.id == game.GameId);
                    if (wantedItem != null)
                    {
                        gameName = wantedItem.product.title.RemoveTrademarks();
                        correctSyncJson = true;
                    }
                    else
                    {
                        File.Delete(nileLibSyncJsonPath);
                    }
                }
            }

            if (!correctSyncJson)
            {
                BufferedCommandResult syncLibResult = await Cli.Wrap(ClientExecPath)
                                                               .WithArguments(new[] { "library", "sync" })
                                                               .WithEnvironmentVariables(GetDefaultEnvironmentVariables())
                                                               .AddCommandToLog()
                                                               .WithValidation(CommandResultValidation.None)
                                                               .ExecuteBufferedAsync();
                var syncErrorMessage = syncLibResult.StandardError;
                if (syncLibResult.ExitCode != 0 || syncErrorMessage.Contains("Error"))
                {
                    if (syncErrorMessage.Contains("not logged in"))
                    {
                        playniteAPI.Dialogs.ShowErrorMessage(
                            LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteMetadataDownloadError,
                                new Dictionary<string, IFluentType>
                                {
                                    ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteLoginRequired)
                                }), gameName);
                    }
                    else
                    {
                        playniteAPI.Dialogs.ShowErrorMessage(
                            LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteMetadataDownloadError,
                                new Dictionary<string, IFluentType>
                                { ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.CommonCheckLog) }), gameName);
                    }

                    logger.Error(syncErrorMessage);
                    return gameName;
                }

                var nileLibyncJsonContent = FileSystem.ReadFileAsStringSafe(nileLibSyncJsonPath);
                var nileLibyncJson = Serialization.FromJson<List<NileLibraryFile.NileGames>>(nileLibyncJsonContent);
                var wantedItem = nileLibSyncJson.FirstOrDefault(i => i.product.id == game.GameId);
                if (wantedItem != null)
                {
                    gameName = wantedItem.product.title.RemoveTrademarks();
                }
            }

            return gameName;
        }

        public static async Task<GameDownloadInfo> GetGameInfo(
            DownloadManagerData.Download gameData, bool skipRefreshing = false, bool silently = false, bool forceRefreshCache = false)
        {
            var gameID = gameData.gameID;
            var manifest = new GameDownloadInfo();
            var playniteAPI = API.Instance;
            var logger = LogManager.GetLogger();
            var cacheInfoPath = NileLibrary.Instance.GetCachePath("infocache");
            var cacheInfoFile = Path.Combine(cacheInfoPath, gameID + ".json");
            if (!Directory.Exists(cacheInfoPath))
            {
                Directory.CreateDirectory(cacheInfoPath);
            }

            bool correctJson = false;
            if (File.Exists(cacheInfoFile))
            {
                if (!skipRefreshing)
                {
                    if (File.GetLastWriteTime(cacheInfoFile) < DateTime.Now.AddDays(-7) || forceRefreshCache)
                    {
                        var metadataFile = Path.Combine(ConfigPath, "metadata", gameID + ".json");
                        if (File.Exists(metadataFile))
                        {
                            File.Delete(metadataFile);
                        }

                        File.Delete(cacheInfoFile);
                    }
                }
            }

            if (File.Exists(cacheInfoFile))
            {
                var content = FileSystem.ReadFileAsStringSafe(cacheInfoFile);
                if (!content.IsNullOrWhiteSpace() && Serialization.TryFromJson(content, out manifest))
                {
                    if (manifest != null && manifest.download_size != 0)
                    {
                        correctJson = true;
                    }
                }
            }

            if (!correctJson)
            {
                var game = new Game
                {
                    GameId = gameData.gameID,
                    Name = gameData.name
                };
                if (manifest != null)
                {
                    manifest.title = await SyncLibIfNeeded(game);
                    BufferedCommandResult result = await Cli.Wrap(ClientExecPath)
                                                            .WithArguments(new[] { "install", gameID, "--info", "--json" })
                                                            .WithEnvironmentVariables(GetDefaultEnvironmentVariables())
                                                            .AddCommandToLog()
                                                            .WithValidation(CommandResultValidation.None)
                                                            .ExecuteBufferedAsync();
                    var errorMessage = result.StandardError;
                    if (result.ExitCode != 0 || errorMessage.Contains("ERROR") || errorMessage.Contains("CRITICAL") ||
                        errorMessage.Contains("Error"))
                    {
                        logger.Error(result.StandardError);
                        if (!silently)
                        {
                            if (result.StandardError.Contains("not logged in"))
                            {
                                playniteAPI.Dialogs.ShowErrorMessage(
                                    LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteMetadataDownloadError,
                                        new Dictionary<string, IFluentType>
                                        {
                                            ["var0"] = (FluentString)LocalizationManager.Instance.GetString(
                                                LOC.ThirdPartyPlayniteLoginRequired)
                                        }), gameData.name);
                            }
                            else
                            {
                                playniteAPI.Dialogs.ShowErrorMessage(
                                    LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteMetadataDownloadError,
                                        new Dictionary<string, IFluentType>
                                        { ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.CommonCheckLog) }),
                                    gameData.name);
                            }
                        }

                        manifest.errorDisplayed = true;
                    }
                    else
                    {
                        var newManifest = Serialization.FromJson<GameDownloadInfo>(result.StandardOutput);
                        manifest.download_size = newManifest.download_size;
                        File.WriteAllText(cacheInfoFile, Serialization.ToJson(manifest));
                    }
                }
            }

            return manifest;
        }

        public static void MigrateAmazonManifest(string installDirectory, string gameId)
        {
            var parentDirectory = Directory.GetParent(installDirectory).FullName;
            var folderName = new DirectoryInfo(installDirectory).Name;
            var installDataDir = Path.Combine(parentDirectory, "__InstallData__", folderName);
            var manifestsDir = Path.Combine(installDataDir, "Manifests");
            var nileManifestsPath = Path.Combine(ConfigPath, "manifests");
            if (!File.Exists(Path.Combine(nileManifestsPath, $"{gameId}.raw")))
            {
                if (Directory.Exists(manifestsDir))
                {
                    string[] filePaths = Directory.GetFiles(manifestsDir, "*.manifest");
                    var manifestPath = filePaths[0];
                    if (!manifestPath.IsNullOrEmpty())
                    {
                        if (!Directory.Exists(nileManifestsPath))
                        {
                            Directory.CreateDirectory(nileManifestsPath);
                        }

                        File.Copy(manifestPath, Path.Combine(nileManifestsPath, $"{gameId}.raw"));
                    }
                }
            }
        }


        public static async Task AddGameToInstalledList(Game game)
        {
            await SyncLibIfNeeded(game);
            var installListPath = Path.Combine(ConfigPath, "installed.json");
            var installedList = new List<InstalledGames.Installed>();
            if (File.Exists(installListPath))
            {
                var installListContent = FileSystem.ReadFileAsStringSafe(installListPath);
                if (!installListContent.IsNullOrWhiteSpace())
                {
                    installedList = Serialization.FromJson<List<InstalledGames.Installed>>(installListContent);
                }
            }

            var folderName = new DirectoryInfo(game.InstallDirectory).Name;
            var parentDirectory = Directory.GetParent(game.InstallDirectory)?.FullName;
            if (parentDirectory != null)
            {
                var installDataDir = Path.Combine(parentDirectory, "__InstallData__", folderName);
                var installDataFile = Path.Combine(installDataDir, "product_data.json");

                MigrateAmazonManifest(game.InstallDirectory, game.GameId);

                if (File.Exists(installDataFile))
                {
                    var installDataFileContent = FileSystem.ReadFileAsStringSafe(installDataFile);
                    if (!installDataFileContent.IsNullOrWhiteSpace())
                    {
                        var installDataJson = Serialization.FromJson<AmazonProductData>(installDataFileContent);
                        game.Version = installDataJson.InstalledVersion;
                    }
                }
            }

            if (installedList.FirstOrDefault(i => i.id == game.GameId) == null)
            {
                double gameSize = 0;
                if (game.InstallSize != null)
                {
                    gameSize = (double)game.InstallSize;
                }
                else
                {
                    gameSize = FileSystem.GetDirectorySize(game.InstallDirectory, false);
                }

                var installedInfo = new InstalledGames.Installed
                {
                    id = game.GameId,
                    path = game.InstallDirectory,
                    size = gameSize,
                    version = game.Version
                };
                installedList.Add(installedInfo);
            }

            var commonHelpers = NileLibrary.Instance.commonHelpers;
            commonHelpers.SaveJsonSettingsToFile(installedList, ConfigPath, "installed");
        }

        public static List<InstalledGames.Installed> GetInstalledAppList()
        {
            var installListPath = Path.Combine(ConfigPath, "installed.json");
            var list = new List<InstalledGames.Installed>();
            if (File.Exists(installListPath))
            {
                var content = FileSystem.ReadFileAsStringSafe(installListPath);
                if (!content.IsNullOrWhiteSpace() && Serialization.TryFromJson(content, out List<InstalledGames.Installed> nonEmptyList))
                {
                    list = nonEmptyList;
                }
            }

            return list;
        }

        public static void ShowNotInstalledError()
        {
            var playniteAPI = API.Instance;
            var options = new List<MessageBoxOption>
            {
                new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteInstallGame)),
                new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteOkLabel)),
            };
            var result = playniteAPI.Dialogs.ShowMessage(LocalizationManager.Instance.GetString(LOC.CommonLauncherNotInstalled),
                "Nile (Amazon Games) library integration", MessageBoxImage.Information, options);
            if (result == options[0])
            {
                GlobalCommands.NavigateUrl(
                    "https://github.com/hawkeye116477/playnite-nile-plugin/wiki/Troubleshooting#nile-is-not-installed");
            }
        }

        public static async Task CheckForLauncherUpdates(bool displayMessages = true)
        {
            var playniteAPI = API.Instance;
            var versionInfoContent = await GetVersionInfoContent();
            var newFixedTag = Regex.Replace(versionInfoContent.Tag_name, @"[^\d\.]", "");
            if (versionInfoContent.Tag_name != null && Version.TryParse(newFixedTag, out Version newValidVersion))
            {
                var newVersion = new Version(newFixedTag);
                var oldVersion = new Version(await GetLauncherVersion());
                if (oldVersion.CompareTo(newVersion) < 0)
                {
                    var options = new List<MessageBoxOption>
                    {
                        new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.CommonViewChangelog)),
                        new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteInstallGame)),
                        new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteOkLabel)),
                    };
                    var result = playniteAPI.Dialogs.ShowMessage(
                        LocalizationManager.Instance.GetString(LOC.CommonNewVersionAvailable,
                            new Dictionary<string, IFluentType>
                            { ["appName"] = (FluentString)"Nile", ["appVersion"] = (FluentString)newVersion.ToString() }),
                        LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteUpdaterWindowTitle), MessageBoxImage.Information,
                        options);
                    if (result == options[0])
                    {
                        var changelogURL = versionInfoContent.Html_url;
                        GlobalCommands.NavigateUrl(changelogURL);
                    }
                    else if (result == options[1])
                    {
                        var newAsset = versionInfoContent.Assets.FirstOrDefault(a =>
                            a.Browser_download_url.Contains($"{versionInfoContent.Tag_name}/nile")
                            && a.Browser_download_url.EndsWith(".exe"));
                        if (newAsset != null)
                        {
                            var appsToUpdate = new Dictionary<string, UpdateInfo>();
                            var appTitle = "Nile Launcher";
                            var updateInfo = new UpdateInfo
                            {
                                Install_path = Path.GetDirectoryName(InstallationPath),
                                OldVersion = oldVersion.ToString(),
                                Version = newVersion.ToString(),
                                Download_size = newAsset.Size,
                                Title = appTitle,
                            };
                            appsToUpdate.Add("nile-launcher", updateInfo);
                            if (appsToUpdate.Count > 0)
                            {
                                Window window = playniteAPI.Dialogs.CreateWindow(new WindowCreationOptions
                                {
                                    ShowMaximizeButton = false,
                                });
                                window.DataContext = appsToUpdate;
                                window.Title = $"{LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteExtensionsUpdates)}";
                                window.Content = new NileUpdaterView();
                                window.Owner = playniteAPI.Dialogs.GetCurrentAppWindow();
                                window.SizeToContent = SizeToContent.WidthAndHeight;
                                window.MinWidth = 600;
                                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                                window.ShowDialog();
                            }
                        }
                    }
                }
                else
                {
                    if (displayMessages)
                    {
                        playniteAPI.Dialogs.ShowMessage(LocalizationManager.Instance.GetString(LOC.CommonNoUpdatesAvailable));
                    }
                }
            }
            else
            {
                if (displayMessages)
                {
                    playniteAPI.Dialogs.ShowErrorMessage(
                        LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteUpdateCheckFailMessage), "Nile Launcher");
                }
                else
                {
                    var logger = LogManager.GetLogger();
                    logger.Error("An error occured during checking for Nile launcher update");
                }
            }
        }

        public static void CompleteGameInstallation(string gameId, string installDirectory)
        {
            var gameSettings = NileGameSettingsView.LoadGameSettings(gameId);
            var gameConfig = GetGameConfiguration(installDirectory);
            if (gameConfig.PostInstall.Count > 0)
            {
                foreach (var depend in gameConfig.PostInstall)
                {
                    var dependExe = Path.GetFullPath(Path.Combine(installDirectory, depend.Command));
                    if (File.Exists(dependExe))
                    {
                        var process = ProcessStarter.StartProcess(dependExe, string.Join(" ", depend.Args));
                        process.WaitForExit();
                    }
                }
            }

            gameSettings.IsFullyInstalled = true;
            var commonHelpers = NileLibrary.Instance.commonHelpers;
            commonHelpers.SaveJsonSettingsToFile(gameSettings, "GamesSettings", gameId, true);
        }
    }
}