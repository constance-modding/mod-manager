using ModDb.Models;

namespace Manager.Core.Tests;

public class DependencyResolverTests
{
    private readonly DependencyResolver _resolver = new();

    [Fact]
    public void SimpleChainInstallsDependenciesFirst()
    {
        ModDatabase database = Database(
            Mod("b", Ver("1.0.0")),
            Mod("a", Ver("1.0.0", dependencies: new Dictionary<string, string> { ["b"] = "^1.0.0" })));

        ResolutionPlan plan = Resolve(database, [new ModRequest("a")]);

        Assert.True(plan.Success, plan.Error!);
        Assert.Equal(new[] { "b", "a" }, plan.Operations.Select(operation => operation.ModId));
        Assert.All(plan.Operations, operation => Assert.Equal(PlannedModAction.Install, operation.Action));
    }

    [Fact]
    public void SelectsHighestSatisfyingVersion()
    {
        ModDatabase database = Database(Mod("b", Ver("1.0.0"), Ver("1.2.0"), Ver("2.0.0")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("b", "^1.0.0")]);

        Assert.True(plan.Success, plan.Error!);
        Assert.Equal("1.2.0", Assert.Single(plan.Operations).Version);
    }

    [Fact]
    public void RangeConflictBetweenRequestsFails()
    {
        ModDatabase database = Database(
            Mod("b", Ver("1.0.0"), Ver("2.0.0")),
            Mod("a", Ver("1.0.0", dependencies: new Dictionary<string, string> { ["b"] = "^2.0.0" })));

        ResolutionPlan plan = Resolve(
            database,
            [new ModRequest("b", "^1.0.0"), new ModRequest("a")]);

        Assert.False(plan.Success);
        Assert.Contains("'b'", plan.Error!);
    }

    [Fact]
    public void NoVersionSatisfiesRangeFails()
    {
        ModDatabase database = Database(Mod("b", Ver("1.0.0"), Ver("2.0.0")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("b", "^9.0.0")]);

        Assert.False(plan.Success);
        Assert.Contains("No version of 'b' satisfies the range", plan.Error!);
    }

    [Fact]
    public void ConflictDeclarationFails()
    {
        ModDatabase database = Database(
            Mod("a", Ver("1.0.0", conflicts: ["c"])),
            Mod("c", Ver("1.0.0")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("a"), new ModRequest("c")]);

        Assert.False(plan.Success);
        Assert.Contains("conflicts with 'c'", plan.Error!);
    }

    [Fact]
    public void ConflictWithInstalledEnabledModFails()
    {
        ModDatabase database = Database(Mod("a", Ver("1.0.0", conflicts: ["c"])));

        ResolutionPlan plan = Resolve(database, [new ModRequest("a")], [Installed("c", "1.0.0")]);

        Assert.False(plan.Success);
        Assert.Contains("conflicts with the installed mod 'c'", plan.Error!);
    }

    [Fact]
    public void ConflictWithDisabledInstalledModIsAllowed()
    {
        ModDatabase database = Database(Mod("a", Ver("1.0.0", conflicts: ["c"])));

        ResolutionPlan plan = Resolve(database, [new ModRequest("a")], [Installed("c", "1.0.0", enabled: false)]);

        Assert.True(plan.Success, plan.Error!);
    }

    [Fact]
    public void GameVersionIncompatibleVersionIsSkipped()
    {
        ModDatabase database = Database(Mod("b",
            Ver("1.0.0", gameVersion: ">=2.0.0"),
            Ver("1.1.0", gameVersion: ">=1.0.0")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("b")], gameVersion: "1.5.0");

        Assert.True(plan.Success, plan.Error!);
        Assert.Equal("1.1.0", Assert.Single(plan.Operations).Version);
    }

    [Fact]
    public void NoGameVersionCompatibleVersionFails()
    {
        ModDatabase database = Database(Mod("b", Ver("1.0.0", gameVersion: ">=2.0.0")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("b")], gameVersion: "1.5.0");

        Assert.False(plan.Success);
        Assert.Contains("compatible with game version '1.5.0'", plan.Error!);
    }

    [Fact]
    public void UnknownGameVersionDoesNotBlock()
    {
        ModDatabase database = Database(Mod("b", Ver("1.0.0", gameVersion: ">=2.0.0")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("b")], gameVersion: "not-a-version");

        Assert.True(plan.Success, plan.Error!);
        Assert.Contains(plan.Warnings, warning => warning.Contains("not-a-version", StringComparison.Ordinal));
        Assert.Equal("1.0.0", Assert.Single(plan.Operations).Version);
    }

    [Fact]
    public void RequiredModsAreAddedWhenPlanning()
    {
        ModDatabase database = Database(
            RequiredMod("kit", Ver("1.0.0")),
            Mod("a", Ver("1.0.0")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("a")]);

        Assert.True(plan.Success, plan.Error!);
        Assert.Contains(plan.Operations, operation => operation.ModId == "kit");
    }

    [Fact]
    public void RequiredModsAreAddedWhenModsInstalled()
    {
        ModDatabase database = Database(
            RequiredMod("kit", Ver("1.0.0")),
            Mod("other", Ver("1.0.0")));

        ResolutionPlan plan = Resolve(database, [], [Installed("other", "1.0.0")]);

        Assert.True(plan.Success, plan.Error!);
        Assert.Equal("kit", Assert.Single(plan.Operations).ModId);
    }

    [Fact]
    public void RequiredModAlreadyInstalledIsNotReplanned()
    {
        ModDatabase database = Database(
            RequiredMod("kit", Ver("2.0.0")),
            Mod("a", Ver("1.0.0")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("a")], [Installed("kit", "1.0.0")]);

        Assert.True(plan.Success, plan.Error!);
        Assert.DoesNotContain(plan.Operations, operation => operation.ModId == "kit");
    }

    [Fact]
    public void DependencyCycleTerminates()
    {
        ModDatabase database = Database(
            Mod("a", Ver("1.0.0", dependencies: new Dictionary<string, string> { ["b"] = "^1.0.0" })),
            Mod("b", Ver("1.0.0", dependencies: new Dictionary<string, string> { ["a"] = "^1.0.0" })));

        ResolutionPlan plan = Resolve(database, [new ModRequest("a")]);

        Assert.True(plan.Success, plan.Error!);
        Assert.Equal(2, plan.Operations.Count);
        Assert.Contains(plan.Warnings, warning => warning.Contains("cycle", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MissingDependencyFails()
    {
        ModDatabase database = Database(
            Mod("a", Ver("1.0.0", dependencies: new Dictionary<string, string> { ["ghost"] = "^1.0.0" })));

        ResolutionPlan plan = Resolve(database, [new ModRequest("a")]);

        Assert.False(plan.Success);
        Assert.Contains("Missing dependency 'ghost'", plan.Error!);
    }

    [Fact]
    public void InstalledVersionIsKeptWhenItSatisfies()
    {
        ModDatabase database = Database(
            Mod("b", Ver("1.0.0"), Ver("2.0.0")),
            Mod("a", Ver("1.0.0", dependencies: new Dictionary<string, string> { ["b"] = "^1.0.0" })));

        ResolutionPlan plan = Resolve(database, [new ModRequest("a")], [Installed("b", "1.0.0")]);

        Assert.True(plan.Success, plan.Error!);
        Assert.Equal("a", Assert.Single(plan.Operations).ModId);
    }

    [Fact]
    public void BepInExIsManagedByInstallerAndSkipped()
    {
        ModDatabase database = Database(
            Mod("bepinex", Ver("5.4.23+6")),
            Mod("a", Ver("1.0.0", dependencies: new Dictionary<string, string> { ["bepinex"] = "^5.4.23" })));

        ResolutionPlan plan = Resolve(database, [new ModRequest("a"), new ModRequest("bepinex")]);

        Assert.True(plan.Success, plan.Error!);
        Assert.Equal("a", Assert.Single(plan.Operations).ModId);
        Assert.Contains(plan.Warnings, warning => warning.Contains("bepinex", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RangeIntersectionOfRequestAndDependencyFailsWhenEmpty()
    {
        ModDatabase database = Database(
            Mod("b", Ver("1.0.0"), Ver("1.5.0"), Ver("2.0.0")),
            Mod("a", Ver("1.0.0", dependencies: new Dictionary<string, string> { ["b"] = "^2.0.0" })));

        ResolutionPlan plan = Resolve(database, [new ModRequest("b", "^1.0.0"), new ModRequest("a")]);

        Assert.False(plan.Success);
        Assert.Contains("'b'", plan.Error!);
        Assert.Contains("satisfies all required ranges", plan.Error!);
    }

    [Fact]
    public void ConstraintRestartPicksVersionSatisfyingAllRanges()
    {
        ModDatabase database = Database(
            Mod("b", Ver("1.0.0"), Ver("2.0.0")),
            Mod("a", Ver("1.0.0", dependencies: new Dictionary<string, string> { ["b"] = "^1.0.0" })));

        ResolutionPlan plan = Resolve(database, [new ModRequest("b", ">=1.0.0"), new ModRequest("a")]);

        Assert.True(plan.Success, plan.Error!);
        Assert.Equal(new[] { "b", "a" }, plan.Operations.Select(operation => operation.ModId));
        Assert.Equal("1.0.0", plan.Operations[0].Version);
        Assert.All(plan.Operations, operation => Assert.Equal(PlannedModAction.Install, operation.Action));
    }

    [Fact]
    public void UpgradingDependencyWouldBreakInstalledDependent()
    {
        ModDatabase database = Database(
            Mod("x", Ver("1.0.0"), Ver("2.0.0")),
            Mod("y", Ver("1.0.0", dependencies: new Dictionary<string, string> { ["x"] = "^1.0.0" })));

        ResolutionPlan plan = Resolve(
            database,
            [new ModRequest("x", "2.0.0")],
            [Installed("x", "1.0.0"), Installed("y", "1.0.0", dependencies: new Dictionary<string, string> { ["x"] = "^1.0.0" })]);

        Assert.False(plan.Success);
        Assert.Contains("would break 'y'", plan.Error!);
    }

    [Fact]
    public void InstalledModConflictingWithPlannedModFails()
    {
        ModDatabase database = Database(
            Mod("z", Ver("1.0.0")),
            Mod("a", Ver("1.0.0")));

        InstalledMod installedA = new()
        {
            Id = "a",
            InstallPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "a"),
            Manifest = new ModManifest
            {
                Id = "a",
                Name = "a",
                Author = "test",
                Version = "1.0.0",
                Conflicts = ["z"],
            },
            Version = "1.0.0",
            IsEnabled = true,
        };

        ResolutionPlan plan = Resolve(database, [new ModRequest("z")], [installedA]);

        Assert.False(plan.Success);
        Assert.Contains("conflicts with 'z'", plan.Error!);
    }

    [Fact]
    public void FourPartGameVersionIsNormalizedForRangeChecks()
    {
        ModDatabase database = Database(Mod("b", Ver("1.0.0", gameVersion: ">=1.1.0")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("b")], gameVersion: "1.1.3.11845");

        Assert.True(plan.Success, plan.Error!);
        Assert.Equal("1.0.0", Assert.Single(plan.Operations).Version);
    }

    [Fact]
    public void FourPartGameVersionFailsIncompatibleRange()
    {
        ModDatabase database = Database(Mod("b", Ver("1.0.0", gameVersion: ">=1.2.0")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("b")], gameVersion: "1.1.3.11845");

        Assert.False(plan.Success);
        Assert.Contains("1.1.3+11845", plan.Error!);
    }

    [Fact]
    public void PlainInstallSkipsPrereleaseWhenStableExists()
    {
        ModDatabase database = Database(Mod("b", Ver("1.0.0"), Ver("2.0.0-beta.1")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("b")]);

        Assert.True(plan.Success, plan.Error!);
        Assert.Equal("1.0.0", Assert.Single(plan.Operations).Version);
    }

    [Fact]
    public void ExplicitPrereleaseRangeSelectsPrerelease()
    {
        ModDatabase database = Database(Mod("b", Ver("1.0.0"), Ver("2.0.0-beta.1")));

        ResolutionPlan plan = Resolve(database, [new ModRequest("b", ">=2.0.0-beta.1")]);

        Assert.True(plan.Success, plan.Error!);
        Assert.Equal("2.0.0-beta.1", Assert.Single(plan.Operations).Version);
    }

    private ResolutionPlan Resolve(
        ModDatabase database,
        ModRequest[] requests,
        InstalledMod[]? installed = null,
        string? gameVersion = null) =>
        _resolver.Resolve(new ResolutionRequest
        {
            Requests = requests,
            Database = database,
            InstalledMods = installed ?? [],
            GameVersion = gameVersion,
        });

    private static ModDatabase Database(params DatabaseMod[] mods) => new() { Mods = mods };

    private static DatabaseMod Mod(string id, params DatabaseModVersion[] versions) => new()
    {
        Id = id,
        Name = id,
        Author = "test",
        Repo = "https://example.invalid/" + id,
        Versions = versions,
    };

    private static DatabaseMod RequiredMod(string id, params DatabaseModVersion[] versions) => new()
    {
        Id = id,
        Name = id,
        Author = "test",
        Repo = "https://example.invalid/" + id,
        Required = true,
        Versions = versions,
    };

    private static DatabaseModVersion Ver(
        string version,
        string? gameVersion = null,
        IReadOnlyDictionary<string, string>? dependencies = null,
        IReadOnlyList<string>? conflicts = null) => new()
    {
        Version = version,
        Url = "https://example.invalid/" + version + ".zip",
        Sha256 = new string('0', 64),
        Size = 1,
        GameVersion = gameVersion,
        Dependencies = dependencies ?? new Dictionary<string, string>(),
        Conflicts = conflicts ?? [],
    };

    private static InstalledMod Installed(
        string id,
        string version,
        bool enabled = true,
        IReadOnlyDictionary<string, string>? dependencies = null) => new()
    {
        Id = id,
        InstallPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), id),
        Manifest = new ModManifest
        {
            Id = id,
            Name = id,
            Author = "test",
            Version = version,
            Dependencies = dependencies ?? new Dictionary<string, string>(),
        },
        Version = version,
        IsEnabled = enabled,
    };
}
