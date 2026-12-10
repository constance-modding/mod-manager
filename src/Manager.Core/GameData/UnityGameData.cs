using System.Text.RegularExpressions;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Manager.Core.GameData;

// Not thread-safe: a single instance is intended to be used from one worker thread at a time.
public sealed partial class UnityGameData : IDisposable
{
    private const int MonoBehaviourTypeId = 114;
    private const int Texture2DTypeId = 28;
    private const int FontTypeId = 128;
    private const int SpriteTypeId = 213;
    private const int PlayerSettingsTypeId = 129;
    private static readonly Regex VersionStringRegex = new("^[0-9][0-9A-Za-z.+-]*$", RegexOptions.Compiled);
    private static readonly Regex PlayerLogBuildRegex = new(@"Build:\s+([0-9][0-9A-Za-z.+-]*)", RegexOptions.Compiled);

    private readonly AssetsManager _assetsManager;
    private readonly Dictionary<string, SourceEntry> _sourcesByName = new(StringComparer.Ordinal);
    private readonly Dictionary<AssetsFileInstance, string> _displayNameByInstance = new();
    private readonly string _cacheDirectory;
    private string _unityVersion = string.Empty;
    private GameVersionInfo? _gameVersion;
    private bool _disposed;
    private TextureCacheKey? _decodedTextureKey;
    private DecodedTexture? _decodedTexture;

    private UnityGameData(
        AssetsManager assetsManager,
        string gameDirectory,
        string dataDirectory,
        string cacheDirectory)
    {
        _assetsManager = assetsManager;
        GameDirectory = gameDirectory;
        DataDirectory = dataDirectory;
        _cacheDirectory = cacheDirectory;
    }

    public string GameDirectory { get; }

    public string DataDirectory { get; }

    public string CacheDirectory => _cacheDirectory;

    public string UnityVersion => _unityVersion;

    public GameVersionInfo? GameVersion => _gameVersion;

    public string? ApplicationVersion => _gameVersion?.Raw;

    public bool ClassDataLoaded => _assetsManager.ClassDatabase != null;

    public IReadOnlyList<string> SourceFiles
    {
        get
        {
            EnsureNotDisposed();
            return _sourcesByName.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public static UnityGameData Open(
        string gameDirectory,
        string cacheDirectory,
        Func<string, bool>? includeFile = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(gameDirectory))
        {
            throw new DirectoryNotFoundException($"Game directory not found: {gameDirectory}");
        }

        string dataDirectory = GameFileScanner.ResolveDataDirectory(gameDirectory);
        var assetsManager = new AssetsManager { UseQuickLookup = true };
        var data = new UnityGameData(assetsManager, gameDirectory, dataDirectory, cacheDirectory);

        data.LoadSources(includeFile, cancellationToken);
        data._unityVersion = data.DetectUnityVersion();
        data._gameVersion = GameVersionInfo.FromRaw(data.ReadApplicationVersion(cancellationToken));

        return data;
    }

    public static Task<UnityGameData> OpenAsync(
        string gameDirectory,
        string cacheDirectory,
        Func<string, bool>? includeFile = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Open(gameDirectory, cacheDirectory, includeFile, cancellationToken), cancellationToken);

    private void LoadSources(Func<string, bool>? includeFile, CancellationToken cancellationToken)
    {
        var (bundles, rawFiles) = GameFileScanner.Scan(DataDirectory);

        foreach (string bundlePath in bundles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ShouldInclude(includeFile, bundlePath))
            {
                continue;
            }

            BundleFileInstance bundle;
            try
            {
                bundle = _assetsManager.LoadBundleFile(bundlePath, unpackIfPacked: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                continue;
            }

            var loaded = new List<AssetsFileInstance>();
            string bundleFileName = Path.GetFileName(bundlePath);
            foreach (string internalName in bundle.file.GetAllFileNames())
            {
                AssetsFileInstance? instance = TryLoadFromBundle(bundle, internalName);
                if (instance != null)
                {
                    loaded.Add(instance);
                }
            }

            bool single = loaded.Count == 1;
            foreach (AssetsFileInstance instance in loaded)
            {
                string displayName = single
                    ? bundleFileName
                    : $"{bundleFileName}/{instance.name}";
                RegisterSource(displayName, instance);
            }
        }

        foreach (string rawPath in rawFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ShouldInclude(includeFile, rawPath))
            {
                continue;
            }

            AssetsFileInstance? instance = TryLoadRawFile(rawPath);
            if (instance != null)
            {
                RegisterSource(Path.GetFileName(rawPath), instance);
            }
        }
    }

    private static bool ShouldInclude(Func<string, bool>? includeFile, string path) =>
        includeFile == null || includeFile(Path.GetFileName(path));

    private AssetsFileInstance? TryLoadFromBundle(BundleFileInstance bundle, string internalName)
    {
        try
        {
            AssetsFileInstance instance = _assetsManager.LoadAssetsFileFromBundle(bundle, internalName);
            return instance?.file?.Metadata != null ? instance : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private AssetsFileInstance? TryLoadRawFile(string path)
    {
        try
        {
            AssetsFileInstance instance = _assetsManager.LoadAssetsFile(path);
            return instance?.file?.Metadata != null ? instance : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private void RegisterSource(string displayName, AssetsFileInstance instance)
    {
        if (_sourcesByName.ContainsKey(displayName))
        {
            int suffix = 2;
            while (_sourcesByName.ContainsKey($"{displayName}#{suffix}"))
            {
                suffix++;
            }

            displayName = $"{displayName}#{suffix}";
        }

        _sourcesByName[displayName] = new SourceEntry(displayName, instance);
        _displayNameByInstance[instance] = displayName;
    }

    private string DetectUnityVersion()
    {
        foreach (SourceEntry source in _sourcesByName.Values)
        {
            string version = source.Instance.file.Metadata.UnityVersion;
            if (!string.IsNullOrEmpty(version))
            {
                return version;
            }
        }

        return string.Empty;
    }

    private bool CanRead(AssetsFileInstance inst) =>
        inst.file.Metadata.TypeTreeEnabled || _assetsManager.ClassDatabase != null;

    private AssetTypeValueField? GetBaseFieldSafe(AssetsFileInstance inst, AssetFileInfo info)
    {
        if (!CanRead(inst))
        {
            if (!EnsureClassData())
            {
                return null;
            }

            if (!CanRead(inst))
            {
                return null;
            }
        }

        try
        {
            return _assetsManager.GetBaseField(inst, info);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    private bool EnsureClassData()
    {
        if (_assetsManager.ClassDatabase != null)
        {
            return true;
        }

        string? tpkPath = TpkProvider.EnsureTpk(_cacheDirectory);
        if (tpkPath == null)
        {
            return false;
        }

        try
        {
            _assetsManager.LoadClassPackage(tpkPath);
            _assetsManager.LoadClassDatabaseFromPackage(_unityVersion);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TryDeleteFile(tpkPath);
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
    }

    private string? ReadApplicationVersion(CancellationToken cancellationToken)
    {
        string? raw = TryReadApplicationVersionRaw(cancellationToken);
        if (raw != null)
        {
            return raw;
        }

        return TryReadApplicationVersionFromPlayerLog();
    }

    private string? TryReadApplicationVersionRaw(CancellationToken cancellationToken)
    {
        SourceEntry? globalManagers = _sourcesByName.Values
            .FirstOrDefault(s => s.DisplayName.Equals("globalgamemanagers", StringComparison.OrdinalIgnoreCase)
                || s.DisplayName.EndsWith("/globalgamemanagers", StringComparison.OrdinalIgnoreCase));
        if (globalManagers == null)
        {
            return null;
        }

        try
        {
            AssetsFileInstance inst = globalManagers.Instance;
            AssetFileInfo? info = inst.file.AssetInfos.FirstOrDefault(i => i.TypeId == PlayerSettingsTypeId);
            if (info == null)
            {
                return null;
            }

            byte[] data;
            lock (inst.LockReader)
            {
                AssetsFileReader reader = inst.file.Reader;
                reader.Position = info.GetAbsoluteByteOffset(inst.file);
                data = reader.ReadBytes((int)info.ByteSize);
            }

            return ScanVersionString(data);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    internal static string? ScanVersionString(byte[] data)
    {
        for (int pos = 0; pos + 4 <= data.Length; pos += 4)
        {
            if (!TryReadLengthString(data, pos, out int len, out string? first) || !IsVersionString(first))
            {
                continue;
            }

            int pos2 = Align4(pos + 4 + len);
            if (pos2 + 4 > data.Length)
            {
                continue;
            }

            if (!TryReadLengthString(data, pos2, out int len2, out string? second) || !IsVersionString(second))
            {
                continue;
            }

            int pos3 = Align4(pos2 + 4 + len2);
            if (pos3 + 4 > data.Length)
            {
                continue;
            }

            if (TryReadLengthString(data, pos3, out _, out string? third) && IsVersionString(third))
            {
                return third;
            }
        }

        return null;
    }

    private static bool IsVersionString(string? value) =>
        value != null && VersionStringRegex.IsMatch(value);

    private static int Align4(int value) => (value + 3) & ~3;

    private static bool TryReadLengthString(byte[] data, int pos, out int length, out string? value)
    {
        length = 0;
        value = null;
        if (pos < 0 || pos + 4 > data.Length)
        {
            return false;
        }

        int len = BitConverter.ToInt32(data, pos);
        if (len < 1 || len > 64 || pos + 4 + len > data.Length)
        {
            return false;
        }

        for (int i = 0; i < len; i++)
        {
            byte b = data[pos + 4 + i];
            if (b < 0x20 || b > 0x7E)
            {
                return false;
            }
        }

        value = System.Text.Encoding.ASCII.GetString(data, pos + 4, len);
        length = len;
        return true;
    }

    private string? TryReadApplicationVersionFromPlayerLog()
    {
        try
        {
            string appInfoPath = Path.Combine(DataDirectory, "app.info");
            if (!File.Exists(appInfoPath))
            {
                return null;
            }

            string[] lines = File.ReadAllLines(appInfoPath);
            if (lines.Length < 2)
            {
                return null;
            }

            string company = lines[0].Trim();
            string product = lines[1].Trim();
            if (company.Length == 0 || product.Length == 0)
            {
                return null;
            }

            string logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow", company, product, "Player.log");
            if (!File.Exists(logPath))
            {
                return null;
            }

            foreach (string line in File.ReadLines(logPath))
            {
                Match match = PlayerLogBuildRegex.Match(line);
                if (match.Success)
                {
                    return match.Groups[1].Value;
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string? GetDisplayName(AssetsFileInstance instance) =>
        _displayNameByInstance.TryGetValue(instance, out string? name) ? name : instance.name;

    private (SourceEntry Source, AssetFileInfo Info)? FindAsset(string sourceFile, long pathId)
    {
        if (!_sourcesByName.TryGetValue(sourceFile, out var source) || source == null)
        {
            return null;
        }

        AssetFileInfo? info = source.Instance.file.GetAssetInfo(pathId);
        return info == null ? null : (source, info);
    }

    public GameAssetInfo? FindAsset(string sourceFile, long pathId, GameAssetKind kind)
    {
        EnsureNotDisposed();
        (SourceEntry Source, AssetFileInfo Info)? found = FindAsset(sourceFile, pathId);
        if (found == null)
        {
            return null;
        }

        return TryReadAssetInfo(found.Value.Source, found.Value.Info, kind);
    }

    public GameAssetInfo? FindAssetByName(string name, GameAssetKind kind, string? preferredSource = null)
    {
        EnsureNotDisposed();
        GameAssetInfo? match = null;
        foreach (GameAssetInfo asset in EnumerateAssetsLazy(kind))
        {
            if (!string.Equals(asset.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (preferredSource != null && string.Equals(asset.SourceFile, preferredSource, StringComparison.OrdinalIgnoreCase))
            {
                return asset;
            }

            match ??= asset;
        }

        return match;
    }

    private void EnsureNotDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(UnityGameData));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _assetsManager.UnloadAll(unloadClassData: false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }

        GC.SuppressFinalize(this);
    }

    private sealed record SourceEntry(string DisplayName, AssetsFileInstance Instance);

    internal readonly record struct TextureCacheKey(string Source, long PathId);

    internal sealed record DecodedTexture(byte[] RgbaBottomUp, int Width, int Height);
}