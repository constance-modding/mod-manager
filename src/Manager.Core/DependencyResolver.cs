using ModDb.Models;

namespace Manager.Core;

public enum PlannedModAction
{
    Install,
    Upgrade,
    Enable,
}

public sealed record ModRequest(string ModId, string? Version = null);

public sealed record ResolutionRequest
{
    public required IReadOnlyList<ModRequest> Requests { get; init; }

    public required ModDatabase Database { get; init; }

    public IReadOnlyList<InstalledMod> InstalledMods { get; init; } = [];

    public string? GameVersion { get; init; }
}

public sealed record PlannedMod(string ModId, string Version, PlannedModAction Action);

public sealed record ResolutionPlan
{
    public IReadOnlyList<PlannedMod> Operations { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public string? Error { get; init; }

    public bool Success => Error is null;
}

public interface IDependencyResolver
{
    ResolutionPlan Resolve(ResolutionRequest request);
}

public sealed class DependencyResolver : IDependencyResolver
{
    public const string BepInExModId = "bepinex";

    public ResolutionPlan Resolve(ResolutionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new Resolution(request).Run();
    }

    private sealed class Resolution
    {
        private const int MaxAttempts = 20;

        private readonly ResolutionRequest _request;
        private readonly Dictionary<string, DatabaseMod> _modsById = new(StringComparer.Ordinal);
        private readonly Dictionary<string, InstalledMod> _installedById = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SemVersion> _installedVersions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _selectedVersionText = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SemVersion> _selectedVersions = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PlannedModAction> _actions = new(StringComparer.Ordinal);
        private readonly List<string> _selectedOrder = [];
        private readonly List<string> _warnings = [];
        private readonly Queue<(string ModId, VersionRange? Range, string RequiredBy)> _queue = new();
        private readonly List<(string ModId, VersionRange? Range, string RequiredBy)> _parsedRequests = [];

        // Accumulated across attempts: a selection that violates one of these ranges forces a restart.
        private readonly Dictionary<string, List<(VersionRange Range, string RequiredBy)>> _constraints = new(StringComparer.Ordinal);

        private bool _bepInExWarned;
        private bool _restart;

        internal Resolution(ResolutionRequest request)
        {
            _request = request;
            foreach (DatabaseMod mod in request.Database.Mods)
            {
                if (!_modsById.ContainsKey(mod.Id))
                {
                    _modsById[mod.Id] = mod;
                }
            }
        }

        internal ResolutionPlan Run()
        {
            SemVersion? gameVersion = ParseGameVersion();

            foreach (InstalledMod mod in _request.InstalledMods)
            {
                if (_installedById.ContainsKey(mod.Id))
                {
                    continue;
                }

                _installedById[mod.Id] = mod;
                string? versionText = mod.Version ?? mod.Manifest?.Version;
                if (versionText != null && SemVersion.TryParse(versionText, out SemVersion? version))
                {
                    _installedVersions[mod.Id] = version!;
                }
            }

            string? requestError = ParseRequests();
            if (requestError != null)
            {
                return Fail(requestError);
            }

            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                _restart = false;
                ResetSelection();

                string? error = ProcessQueue(gameVersion);
                if (error == null && !_restart && (_actions.Count > 0 || _installedById.Count > 0))
                {
                    error = AddMissingRequired(gameVersion);
                }

                if (error == null && !_restart)
                {
                    error = CheckDependentsStillSatisfied();
                }

                if (error == null && !_restart)
                {
                    error = CheckConflicts();
                }

                if (error != null)
                {
                    return Fail(error);
                }

                if (_restart)
                {
                    continue;
                }

                return new ResolutionPlan
                {
                    Operations = BuildOperations(),
                    Warnings = _warnings,
                };
            }

            return Fail("Dependency resolution did not converge.");
        }

        private string? ParseRequests()
        {
            foreach (ModRequest request in _request.Requests)
            {
                if (IsBepInEx(request.ModId))
                {
                    WarnBepInEx();
                    continue;
                }

                if (string.IsNullOrWhiteSpace(request.ModId) || !_modsById.ContainsKey(request.ModId))
                {
                    return $"Mod '{request.ModId}' was not found in the index.";
                }

                VersionRange? range = null;
                if (!string.IsNullOrWhiteSpace(request.Version))
                {
                    if (!VersionRange.TryParse(request.Version, out range))
                    {
                        return $"The version range '{request.Version}' for '{request.ModId}' is not valid.";
                    }
                }

                _parsedRequests.Add((request.ModId, range, $"requested for '{request.ModId}'"));
            }

            return null;
        }

        private SemVersion? ParseGameVersion()
        {
            if (string.IsNullOrWhiteSpace(_request.GameVersion))
            {
                return null;
            }

            if (!GameVersionParser.TryParse(_request.GameVersion, out SemVersion? gameVersion))
            {
                _warnings.Add($"The game version '{_request.GameVersion}' is not valid and was ignored.");
                return null;
            }

            return gameVersion;
        }

        private void ResetSelection()
        {
            _selectedVersionText.Clear();
            _selectedVersions.Clear();
            _actions.Clear();
            _selectedOrder.Clear();
            _queue.Clear();

            foreach ((string modId, VersionRange? range, string requiredBy) in _parsedRequests)
            {
                _queue.Enqueue((modId, range, requiredBy));
            }
        }

        private string? ProcessQueue(SemVersion? gameVersion)
        {
            while (_queue.Count > 0)
            {
                (string modId, VersionRange? range, string requiredBy) = _queue.Dequeue();
                if (IsBepInEx(modId))
                {
                    WarnBepInEx();
                    continue;
                }

                if (range != null)
                {
                    AddConstraint(modId, range, requiredBy);
                }

                if (_selectedVersionText.ContainsKey(modId))
                {
                    if (!SatisfiesAllConstraints(modId, _selectedVersions[modId]))
                    {
                        return HandleConstraintViolation(modId, gameVersion);
                    }

                    continue;
                }

                if (TryKeepInstalled(modId))
                {
                    continue;
                }

                DatabaseMod mod = _modsById[modId];
                List<Candidate> candidates = GetCandidates(mod, range, gameVersion);
                if (candidates.Count == 0)
                {
                    return BuildSelectionError(mod, gameVersion);
                }

                Candidate best = SelectBest(candidates);
                _selectedVersionText[modId] = best.Text;
                _selectedVersions[modId] = best.Version;
                _selectedOrder.Add(modId);
                _actions[modId] = _installedById.ContainsKey(modId)
                    ? PlannedModAction.Upgrade
                    : PlannedModAction.Install;

                string? error = EnqueueDependencies(modId, best.DatabaseVersion);
                if (error != null)
                {
                    return error;
                }
            }

            return null;
        }

        private bool TryKeepInstalled(string modId)
        {
            if (!_installedById.TryGetValue(modId, out InstalledMod? installed) ||
                !_installedVersions.TryGetValue(modId, out SemVersion? installedVersion) ||
                !SatisfiesAllConstraints(modId, installedVersion))
            {
                return false;
            }

            _selectedVersionText[modId] = installed.Version ?? installedVersion.ToString();
            _selectedVersions[modId] = installedVersion;
            _selectedOrder.Add(modId);
            if (!installed.IsEnabled)
            {
                _actions[modId] = PlannedModAction.Enable;
                _warnings.Add($"'{modId}' is installed but disabled and will be enabled.");
            }

            return true;
        }

        private string? HandleConstraintViolation(string modId, SemVersion? gameVersion)
        {
            if (FindBestSatisfyingConstraints(modId, gameVersion) == null)
            {
                return BuildSelectionError(_modsById[modId], gameVersion);
            }

            _restart = true;
            return null;
        }

        private void AddConstraint(string modId, VersionRange range, string requiredBy)
        {
            if (!_constraints.TryGetValue(modId, out List<(VersionRange Range, string RequiredBy)>? constraints))
            {
                constraints = [];
                _constraints[modId] = constraints;
            }

            if (!constraints.Exists(constraint => constraint.Range.Equals(range) && constraint.RequiredBy == requiredBy))
            {
                constraints.Add((range, requiredBy));
            }
        }

        private bool SatisfiesAllConstraints(string modId, SemVersion version)
        {
            if (!_constraints.TryGetValue(modId, out List<(VersionRange Range, string RequiredBy)>? constraints))
            {
                return true;
            }

            foreach ((VersionRange range, _) in constraints)
            {
                if (!range.IsSatisfiedBy(version))
                {
                    return false;
                }
            }

            return true;
        }

        private Candidate? FindBestSatisfyingConstraints(string modId, SemVersion? gameVersion)
        {
            if (!_modsById.TryGetValue(modId, out DatabaseMod? mod))
            {
                return null;
            }

            Candidate? best = null;
            foreach (DatabaseModVersion version in mod.Versions)
            {
                if (!SemVersion.TryParse(version.Version, out SemVersion? semVersion) ||
                    !SatisfiesAllConstraints(modId, semVersion!) ||
                    (gameVersion != null && !IsGameVersionCompatible(mod.Id, version, gameVersion)))
                {
                    continue;
                }

                Candidate candidate = new(version, semVersion!, version.Version);
                if (best == null || VersionOrdering.Compare(candidate.Version, best.Value.Version) > 0)
                {
                    best = candidate;
                }
            }

            return best;
        }

        private List<Candidate> GetCandidates(DatabaseMod mod, VersionRange? range, SemVersion? gameVersion)
        {
            var candidates = new List<Candidate>();
            bool installedAsPrerelease = _installedVersions.TryGetValue(mod.Id, out SemVersion? installedVersion) &&
                installedVersion!.PreRelease != null;
            bool skipPrereleases = range == null && !installedAsPrerelease && HasStableVersion(mod);

            foreach (DatabaseModVersion version in mod.Versions)
            {
                if (!SemVersion.TryParse(version.Version, out SemVersion? semVersion))
                {
                    continue;
                }

                if (range != null && !range.IsSatisfiedBy(semVersion!))
                {
                    continue;
                }

                if (!SatisfiesAllConstraints(mod.Id, semVersion!))
                {
                    continue;
                }

                if (gameVersion != null && !IsGameVersionCompatible(mod.Id, version, gameVersion))
                {
                    continue;
                }

                // A plain install must not pick a prerelease while a stable version exists.
                if (skipPrereleases && semVersion!.PreRelease != null)
                {
                    continue;
                }

                candidates.Add(new Candidate(version, semVersion!, version.Version));
            }

            return candidates;
        }

        private static bool HasStableVersion(DatabaseMod mod)
        {
            foreach (DatabaseModVersion version in mod.Versions)
            {
                if (SemVersion.TryParse(version.Version, out SemVersion? semVersion) && semVersion!.PreRelease == null)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsGameVersionCompatible(string modId, DatabaseModVersion version, SemVersion gameVersion)
        {
            if (string.IsNullOrWhiteSpace(version.GameVersion))
            {
                return true;
            }

            if (!VersionRange.TryParse(version.GameVersion, out VersionRange? constraint))
            {
                _warnings.Add(
                    $"The game version range '{version.GameVersion}' of '{modId}' {version.Version} is not valid and was ignored.");
                return true;
            }

            return constraint!.IsSatisfiedBy(gameVersion);
        }

        private static Candidate SelectBest(List<Candidate> candidates)
        {
            Candidate best = candidates[0];
            foreach (Candidate candidate in candidates)
            {
                if (VersionOrdering.Compare(candidate.Version, best.Version) > 0)
                {
                    best = candidate;
                }
            }

            return best;
        }

        private string BuildSelectionError(DatabaseMod mod, SemVersion? gameVersion)
        {
            if (mod.Versions.Count == 0)
            {
                return $"Mod '{mod.Id}' has no versions in the index.";
            }

            if (_constraints.TryGetValue(mod.Id, out List<(VersionRange Range, string RequiredBy)>? constraints) &&
                constraints.Count > 0)
            {
                string gameNote = gameVersion != null ? $" compatible with game version '{gameVersion}'" : string.Empty;
                if (constraints.Count == 1)
                {
                    (VersionRange Range, string RequiredBy) only = constraints[0];
                    return $"No version of '{mod.Id}' satisfies the range '{only.Range}'{gameNote} ({only.RequiredBy}).";
                }

                string details = string.Join(
                    ", ",
                    constraints.Select(constraint => $"'{constraint.Range}' ({constraint.RequiredBy})"));
                return $"No version of '{mod.Id}' satisfies all required ranges{gameNote}: {details}.";
            }

            return gameVersion != null
                ? $"No version of '{mod.Id}' is compatible with game version '{gameVersion}'."
                : $"Mod '{mod.Id}' has no valid version in the index.";
        }

        private string? EnqueueDependencies(string modId, DatabaseModVersion version)
        {
            foreach ((string dependencyId, string dependencyRange) in version.Dependencies)
            {
                if (IsBepInEx(dependencyId))
                {
                    // A bepinex dependency is normal; the BepInEx installer manages it.
                    continue;
                }

                if (string.IsNullOrWhiteSpace(dependencyId))
                {
                    return $"Missing dependency '' required by '{modId}' was not found in the index.";
                }

                if (!VersionRange.TryParse(dependencyRange, out VersionRange? range))
                {
                    return $"The dependency range '{dependencyRange}' of '{modId}' is not valid.";
                }

                if (!_modsById.ContainsKey(dependencyId))
                {
                    if (_installedVersions.TryGetValue(dependencyId, out SemVersion? installedVersion) &&
                        SatisfiesAllConstraints(dependencyId, installedVersion) &&
                        range!.IsSatisfiedBy(installedVersion))
                    {
                        KeepUnindexedDependency(dependencyId, installedVersion);
                        continue;
                    }

                    return $"Missing dependency '{dependencyId}' required by '{modId}' was not found in the index.";
                }

                _queue.Enqueue((dependencyId, range, $"required by '{modId}'"));
            }

            return null;
        }

        private void KeepUnindexedDependency(string dependencyId, SemVersion installedVersion)
        {
            if (_selectedVersionText.ContainsKey(dependencyId) ||
                !_installedById.TryGetValue(dependencyId, out InstalledMod? installed))
            {
                return;
            }

            _selectedVersionText[dependencyId] = installed.Version ?? installedVersion.ToString();
            _selectedVersions[dependencyId] = installedVersion;
            _selectedOrder.Add(dependencyId);
            if (!installed.IsEnabled)
            {
                _actions[dependencyId] = PlannedModAction.Enable;
                _warnings.Add($"'{dependencyId}' is installed but disabled and will be enabled.");
            }
        }

        private string? AddMissingRequired(SemVersion? gameVersion)
        {
            foreach (DatabaseMod mod in _request.Database.Mods)
            {
                if (!mod.Required || IsBepInEx(mod.Id))
                {
                    continue;
                }

                if (_installedById.ContainsKey(mod.Id) || _selectedVersionText.ContainsKey(mod.Id))
                {
                    continue;
                }

                List<Candidate> candidates = GetCandidates(mod, range: null, gameVersion);
                if (candidates.Count == 0)
                {
                    _warnings.Add($"The required mod '{mod.Id}' has no installable version in the index.");
                    continue;
                }

                Candidate best = SelectBest(candidates);
                _selectedVersionText[mod.Id] = best.Text;
                _selectedVersions[mod.Id] = best.Version;
                _selectedOrder.Add(mod.Id);
                _actions[mod.Id] = PlannedModAction.Install;

                string? error = EnqueueDependencies(mod.Id, best.DatabaseVersion);
                if (error != null)
                {
                    return error;
                }
            }

            return ProcessQueue(gameVersion);
        }

        private string? CheckDependentsStillSatisfied()
        {
            foreach (InstalledMod mod in _installedById.Values)
            {
                if (!mod.IsEnabled || _actions.ContainsKey(mod.Id) || mod.Manifest == null)
                {
                    continue;
                }

                foreach ((string dependencyId, string dependencyRange) in mod.Manifest.Dependencies)
                {
                    if (!_actions.ContainsKey(dependencyId) ||
                        !_selectedVersions.TryGetValue(dependencyId, out SemVersion? selectedVersion))
                    {
                        continue;
                    }

                    if (VersionRange.TryParse(dependencyRange, out VersionRange? range) &&
                        !range!.IsSatisfiedBy(selectedVersion))
                    {
                        return $"Upgrading '{dependencyId}' to {selectedVersion} would break '{mod.Id}' " +
                            $"(requires {dependencyRange}).";
                    }
                }
            }

            return null;
        }

        private string? CheckConflicts()
        {
            foreach (string modId in _selectedOrder)
            {
                if (!_selectedVersionText.TryGetValue(modId, out string? versionText))
                {
                    continue;
                }

                foreach (string conflictId in GetConflictIds(modId, versionText))
                {
                    if (_selectedVersionText.ContainsKey(conflictId))
                    {
                        return $"Mod '{modId}' {versionText} conflicts with '{conflictId}', which is also part of the plan.";
                    }

                    if (_installedById.TryGetValue(conflictId, out InstalledMod? installed) && installed.IsEnabled)
                    {
                        return $"Mod '{modId}' {versionText} conflicts with the installed mod '{conflictId}'.";
                    }
                }
            }

            // Reverse direction: an installed enabled mod outside the plan conflicts with a planned mod.
            foreach (InstalledMod mod in _installedById.Values)
            {
                if (!mod.IsEnabled || _actions.ContainsKey(mod.Id) || mod.Manifest?.Conflicts == null)
                {
                    continue;
                }

                foreach (string conflictId in mod.Manifest.Conflicts)
                {
                    if (_actions.ContainsKey(conflictId))
                    {
                        return $"Mod '{mod.Id}' conflicts with '{conflictId}', which is part of the plan.";
                    }
                }
            }

            return null;
        }

        private IReadOnlyList<string> GetConflictIds(string modId, string versionText)
        {
            DatabaseModVersion? version = FindDatabaseVersion(modId, versionText);
            if (version != null)
            {
                return version.Conflicts;
            }

            if (_installedById.TryGetValue(modId, out InstalledMod? installed) && installed.Manifest != null)
            {
                return installed.Manifest.Conflicts;
            }

            return [];
        }

        private IReadOnlyList<PlannedMod> BuildOperations()
        {
            var selectedSet = new HashSet<string>(_selectedOrder, StringComparer.Ordinal);
            var dependencies = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (string modId in _selectedOrder)
            {
                dependencies[modId] = GetDependencyIds(modId)
                    .Where(dependencyId => selectedSet.Contains(dependencyId))
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
            }

            var emitted = new HashSet<string>(StringComparer.Ordinal);
            var operations = new List<PlannedMod>();
            bool progressed = true;
            while (emitted.Count < _selectedOrder.Count && progressed)
            {
                progressed = false;
                foreach (string modId in _selectedOrder)
                {
                    if (emitted.Contains(modId))
                    {
                        continue;
                    }

                    bool ready = dependencies[modId].All(dependencyId => emitted.Contains(dependencyId));
                    if (ready)
                    {
                        emitted.Add(modId);
                        if (_actions.TryGetValue(modId, out PlannedModAction action))
                        {
                            operations.Add(new PlannedMod(modId, _selectedVersionText[modId], action));
                        }

                        progressed = true;
                    }
                }
            }

            if (emitted.Count < _selectedOrder.Count)
            {
                _warnings.Add("A dependency cycle was detected; the resulting order may not be optimal.");
                foreach (string modId in _selectedOrder)
                {
                    if (emitted.Add(modId) && _actions.TryGetValue(modId, out PlannedModAction action))
                    {
                        operations.Add(new PlannedMod(modId, _selectedVersionText[modId], action));
                    }
                }
            }

            return operations;
        }

        private List<string> GetDependencyIds(string modId)
        {
            DatabaseModVersion? version = FindDatabaseVersion(modId, _selectedVersionText[modId]);
            if (version != null)
            {
                return version.Dependencies.Keys.ToList();
            }

            if (_installedById.TryGetValue(modId, out InstalledMod? installed) && installed.Manifest != null)
            {
                return installed.Manifest.Dependencies.Keys.ToList();
            }

            return [];
        }

        private DatabaseModVersion? FindDatabaseVersion(string modId, string versionText)
        {
            if (!_modsById.TryGetValue(modId, out DatabaseMod? mod))
            {
                return null;
            }

            foreach (DatabaseModVersion version in mod.Versions)
            {
                if (string.Equals(version.Version, versionText, StringComparison.Ordinal))
                {
                    return version;
                }
            }

            return null;
        }

        private void WarnBepInEx()
        {
            if (!_bepInExWarned)
            {
                _bepInExWarned = true;
                _warnings.Add($"'{BepInExModId}' is managed by the BepInEx installer and was skipped.");
            }
        }

        private static bool IsBepInEx(string? modId) =>
            string.Equals(modId, BepInExModId, StringComparison.Ordinal);

        private ResolutionPlan Fail(string error) => new()
        {
            Error = error,
            Warnings = _warnings,
        };

        private readonly record struct Candidate(DatabaseModVersion DatabaseVersion, SemVersion Version, string Text);
    }
}