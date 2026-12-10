using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// One onboarding open in the workbench. Every view re-reads the workspace from disk, so a change made in an
/// editor, by an agent or by git shows up. A column edit is applied to the mapping's text in memory and run;
/// it is written to the mapping file only if the onboarding still fits, changing that one value and nothing
/// else in the file. A large extract runs as a sample of its members, taken once and kept until the extract,
/// source profile or onboarding changes, so every view and preview takes a moment. The extract is read from the
/// settings' extract folder when one is given, or else from the extract folder beside the onboarding.
/// </summary>
public sealed class WorkbenchSession(WorkbenchSettings settings, TimeProvider clock)
{
    private readonly Lock _gate = new();
    private readonly WorkbenchRuns _runs = new(settings, clock);
    private readonly WorkbenchChanges _changes = new();

    public WorkbenchView View()
    {
        lock (_gate)
        {
            return Current();
        }
    }

    /// <summary>
    /// Adds an override to the onboarding and runs again. It is written only when the onboarding still fits and the
    /// override applies to exactly one row; otherwise nothing is written and the problems say why.
    /// </summary>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) AddOverride(OverrideRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_gate)
        {
            var inputs = Read();
            var (yaml, refused) = WorkbenchOverride.Add(inputs.OnboardingYaml, request, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
            if (refused is not null)
            {
                return (null, [refused]);
            }

            var built = _runs.Build(inputs with { OnboardingYaml = yaml! });
            var view = built.View;
            var index = WorkspaceYaml.Deserialize<OnboardingDefinition>(yaml!, "onboarding").Overrides.Count - 1;
            var problems = view.Problems.Where(p => view.Tables.Count == 0 || p.Path == $"overrides[{index}]").ToList();
            if (problems.Count > 0)
            {
                return (null, problems);
            }

            File.WriteAllText(settings.OnboardingPath, yaml);
            return (Show(built), []);
        }
    }

    /// <summary>
    /// One member by business key: their rows in every file and every table, with what each value was made from;
    /// null when the extract, or the sample of a large one, has no such member.
    /// </summary>
    public MemberView? Member(string key)
    {
        lock (_gate)
        {
            var inputs = Read();
            return _runs.RunOf(inputs) is { } run ? new WorkbenchMember(run, Profile(inputs)).Find(key) : null;
        }
    }

    /// <summary>
    /// Adds a worked example of a member that loads, holding every value they load as, and runs again. It is written only
    /// when the onboarding still fits; a name already used is refused.
    /// </summary>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) MakeExample(string key, string name)
    {
        lock (_gate)
        {
            var inputs = Read();
            var (yaml, refused) = WorkbenchExample.Add(inputs, _runs.RunOf(inputs), key, name);
            if (refused is not null)
            {
                return (null, [refused]);
            }

            var built = _runs.Build(inputs with { OnboardingYaml = yaml! });
            if (built.View.Tables.Count == 0)
            {
                return (null, built.View.Problems);
            }

            File.WriteAllText(settings.OnboardingPath, yaml);
            return (Show(built), []);
        }
    }

    private static SourceProfile Profile(OnboardingInputs inputs) => WorkspaceYaml.Deserialize<SourceProfile>(inputs.SourceYaml, "source profile");

    /// <summary>
    /// The extract profiled file by file, values as they are, with how its files appear to join; null, with the
    /// problem, when it cannot be read.
    /// </summary>
    public (ExtractView? Extract, IReadOnlyList<BlueprintDiagnostic> Problems) Extract() => WorkbenchExtract.Read(settings.OnboardingPath, settings.ExtractFolder);

    /// <summary>A short text that changes whenever anything a view shows changes on disk, without running anything.</summary>
    public string Fingerprint() => WorkbenchFingerprint.Of(
        OnboardingFiles(),
        settings.ExtractFolder ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settings.OnboardingPath))!, Workspace.DefaultExtractFolder),
        WorkbenchApproval.PathFor(settings.OnboardingPath));

    /// <summary>The files the onboarding reads, as they are on disk, with the last run's problems on their lines.</summary>
    public IReadOnlyList<WorkbenchFile> Files()
    {
        lock (_gate)
        {
            return Files(Current());
        }
    }

    /// <summary>
    /// Writes a file's new text and runs again, if it is a file the onboarding reads, unchanged since it was opened,
    /// and well-formed as that file. A save that would make the onboarding not fit is still written, with its
    /// problems on their lines: a larger change passes through such states on the way.
    /// </summary>
    public FileSaveResult Save(FileSave save)
    {
        ArgumentNullException.ThrowIfNull(save);
        lock (_gate)
        {
            var file = OnboardingFiles().FirstOrDefault(f => f.Path == save.Path);
            if (WorkbenchFiles.Refusal(file, save) is { } refused)
            {
                return new FileSaveResult(null, Files(Current()), [refused]);
            }

            File.WriteAllText(file!.Location.FullName, save.Text);
            var view = Current();
            return new FileSaveResult(view, Files(view), []);
        }
    }

    private IReadOnlyList<WorkbenchFile> Files(WorkbenchView view) => [.. OnboardingFiles().Select(file => WorkbenchFiles.Read(file, view.Problems))];

    private IReadOnlyList<OnboardingFile> OnboardingFiles()
    {
        var onboarding = new FileInfo(settings.OnboardingPath);
        return WorkbenchFiles.Of(onboarding, Root(onboarding));
    }

    /// <summary>The workspace's folder: the nearest above the onboarding holding <c>workspace.yaml</c>, or the onboarding's own.</summary>
    private static DirectoryInfo Root(FileInfo onboarding)
    {
        for (var folder = onboarding.Directory; folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, Workspace.MarkerFile)))
            {
                return folder;
            }
        }

        return onboarding.Directory!;
    }

    /// <summary>The view of the onboarding as it is now, or of the problem that stops its files being read at all.</summary>
    private WorkbenchView Current()
    {
        try
        {
            return Show(_runs.Build(Read()));
        }
        catch (WorkspaceYamlException ex)
        {
            return WorkbenchViews.Invalid((string?)null, [WorkbenchFiles.Invalid(ex)]);
        }
    }

    /// <summary>
    /// Saves this run's record beside the onboarding as the approved run, which a load loads exactly. Only a full
    /// run that passed can be approved.
    /// </summary>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) Approve()
    {
        lock (_gate)
        {
            var built = _runs.Build(Read());
            if (built.Record is not { } record || built.View.Approval is not { CannotApprove: null })
            {
                return (null, [new BlueprintDiagnostic("APPROVAL_REFUSED", "", built.View.Approval?.CannotApprove ?? "The onboarding does not run, so there is nothing to approve yet.")]);
            }

            File.WriteAllText(WorkbenchApproval.PathFor(settings.OnboardingPath), record.ToJson() + "\n");
            return (Show(built) with { Approval = WorkbenchApproval.Of(record, sampled: false, settings.OnboardingPath) }, []);
        }
    }

    /// <summary>The onboarding as it is on disk now, with the commit its files came from when that can be read.</summary>
    private OnboardingInputs Read()
    {
        var inputs = Workspace.Load(settings.OnboardingPath, settings.ExtractFolder);
        return inputs with { Commit = settings.Commit?.Invoke(inputs.Paths) };
    }

    /// <summary>
    /// Changes how a source column is read and runs again. It is written to the source profile, as that column's line,
    /// only when the onboarding still fits; otherwise nothing is written and the problems say why.
    /// </summary>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) SetSourceColumn(string file, string column, SourceColumnEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        lock (_gate)
        {
            var inputs = Read();
            var (yaml, refused) = WorkbenchSourceColumn.Apply(inputs.SourceYaml, file, column, edit);
            if (refused is not null)
            {
                return (null, [refused]);
            }

            var built = _runs.Build(inputs with { SourceYaml = yaml! });
            if (built.View.Tables.Count == 0)
            {
                return (null, built.View.Problems);
            }

            File.WriteAllText(inputs.Paths[^1], yaml);
            return (Show(built), []);
        }
    }

    /// <returns>The new view when the change was written, or the problems that stopped it.</returns>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) SetColumn(TargetColumn column, string expression) =>
        Apply(column, yaml => YamlText.ReplaceValue(yaml, column.YamlPath, expression));

    /// <summary>Adds a column to a target table, after its last column.</summary>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) AddColumn(TargetColumn column, string expression) =>
        Apply(column, yaml => YamlText.AddValue(yaml, column.ColumnsPath, column.Column, expression));

    /// <summary>Removes a column from a target table.</summary>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) RemoveColumn(TargetColumn column) =>
        Apply(column, yaml => YamlText.RemoveValue(yaml, column.YamlPath));

    /// <summary>
    /// What the onboarding would give with a column filled by <paramref name="expression"/>, written nowhere: the
    /// workbench shows it while a person types. A column the mapping does not have yet is previewed as added.
    /// </summary>
    public (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) Preview(TargetColumn column, string expression) =>
        Apply(column, yaml => column.IsIn(yaml)
            ? YamlText.ReplaceValue(yaml, column.YamlPath, expression)
            : YamlText.AddValue(yaml, column.ColumnsPath, column.Column, expression), write: false);

    /// <summary>Applies an edit to the mapping's text, runs it, and writes it only if the onboarding still fits (and only when asked to).</summary>
    private (WorkbenchView? View, IReadOnlyList<BlueprintDiagnostic> Problems) Apply(TargetColumn column, Func<string, string> edit, bool write = true)
    {
        lock (_gate)
        {
            var inputs = Read();
            string changed;
            try
            {
                changed = edit(inputs.MappingYaml);
            }
            catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
            {
                return (null, [new BlueprintDiagnostic(ex is KeyNotFoundException ? "COLUMN_NOT_FOUND" : "COLUMN_EDIT_REFUSED", column.ToString(), ex.Message)]);
            }

            var built = _runs.Build(inputs with { MappingYaml = changed });
            if (built.View.Tables.Count == 0)
            {
                return (null, built.View.Problems);
            }

            if (!write)
            {
                return (built.View, []);
            }

            File.WriteAllText(inputs.MappingPath!, changed);
            return (Show(built), []);
        }
    }

    /// <summary>
    /// The view of a run that is on disk now, with what changed since the run before the files last changed and
    /// since the approved run, and the fingerprint of the files it shows. Previews and refused changes are built but
    /// never shown this way.
    /// </summary>
    private WorkbenchView Show(WorkbenchRuns.Built built) => built.Record is { } record && built.Result is { } result
        ? built.View with { Changes = _changes.Shown(record, result, built.View.Sample is not null, settings.OnboardingPath), Fingerprint = Fingerprint() }
        : built.View with { Fingerprint = Fingerprint() };
}

/// <summary>What a save gave: the view after it ran, the files with their problems, and what refused it, if anything did.</summary>
public sealed record FileSaveResult(WorkbenchView? View, IReadOnlyList<WorkbenchFile> Files, IReadOnlyList<BlueprintDiagnostic> Problems);
