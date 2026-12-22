using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using static TownPortal.Design;

namespace TownPortal;

internal enum Editor { Installation, Pc, Console, Packs }

public sealed partial class Setup
{
    record DraftFile(int Schema, string Workspace, string Revision, Editor Editor, DateTime Updated, Plan Changes);
    string DraftPath => Path.Combine(Instance, "draft-v1.json");
    static string Revision(Plan saved) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(saved, Json)));

    internal void WriteDraft(Plan saved, Editor editor, Plan changes) =>
        Atomic(DraftPath, JsonSerializer.Serialize(new DraftFile(1, Current.Id, Revision(saved), editor, DateTime.UtcNow, changes), Json));

    internal void ForgetDraft()
    {
        if (File.Exists(DraftPath)) File.Delete(DraftPath);
    }

    internal (Editor Editor, Plan Changes, DateTime Updated)? ReadDraft(Plan saved)
    {
        if (!File.Exists(DraftPath)) return null;
        var file = Read<DraftFile>(DraftPath);
        if (file.Schema != 1 || file.Workspace != Current.Id || file.Revision != Revision(saved) ||
            !Enum.IsDefined(file.Editor) || !saved.Complete || saved.Page != Step.Home)
            throw new InvalidDataException();
        var edit = ValidatePlan(file.Changes);
        // Only replay controls belonging to this editor. Never restore trust or installation state.
        var result = saved.Copy();
        switch (file.Editor)
        {
            case Editor.Installation:
                if (!Enum.IsDefined(edit.Mode) || edit.Mode == Route.Developer && !saved.Advanced)
                    throw new InvalidDataException();
                result.Mode = edit.Mode;
                result.Folder = edit.Folder;
                result.Existing = edit.Existing;
                result.Source = edit.Source;
                break;
            case Editor.Pc: result.Pc = edit.Pc; break;
            case Editor.Console:
                result.Platform = edit.Platform;
                result.Base = edit.Base;
                result.Update = edit.Update;
                result.ConsoleIndex = edit.ConsoleIndex;
                break;
            case Editor.Packs:
                result.Packs = edit.Packs;
                result.PackOrder = edit.PackOrder;
                break;
        }
        return (file.Editor, result, file.Updated.ToLocalTime());
    }
}

public sealed partial class MainWindow
{
    Plan? editing;
    bool dirty, prompting;
    Action? dismissPrompt;
    Editor ActiveEditor => section switch
    {
        Section.Setup => Editor.Installation,
        Section.Packs => Editor.Packs,
        _ => consoleTab ? Editor.Console : Editor.Pc
    };

    static string Label(Editor editor) => editor switch
    {
        Editor.Installation => "Server setup",
        Editor.Packs => "Data packs",
        Editor.Console => "Console data",
        _ => "PC client"
    };

    void Track(Plan draft)
    {
        editing = draft;
        Checkpoint();
    }

    bool Checkpoint()
    {
        if (editing == null) return true;
        var changed = ActiveEditor switch
        {
            Editor.Installation => editing.Mode != plan.Mode || editing.Folder != plan.Folder ||
                editing.Existing != plan.Existing || editing.Source != plan.Source,
            Editor.Packs => editing.Packs != plan.Packs || !editing.PackOrder.SequenceEqual(plan.PackOrder),
            Editor.Console => editing.Platform != plan.Platform || editing.Base != plan.Base ||
                editing.Update != plan.Update || editing.ConsoleIndex != plan.ConsoleIndex,
            _ => editing.Pc != plan.Pc
        };
        if (!changed && !dirty) return true;
        dirty = changed;
        Title = dirty ? "D3TownPortal · Unsaved changes" : "D3TownPortal";
        try
        {
            if (dirty) setup.WriteDraft(plan, ActiveEditor, editing);
            else setup.ForgetDraft();
            return true;
        }
        catch (Exception ex)
        {
            setup.Log.Fail(Operation.WorkspaceSettings, ex);
            message.Text = "Couldn’t update the recovery draft. Check folder access and free space.";
            return false;
        }
    }

    bool DiscardDraft()
    {
        try { setup.ForgetDraft(); }
        catch (Exception ex)
        {
            setup.Log.Fail(Operation.WorkspaceSettings, ex);
            HideSettings(false);
            message.Text = "Couldn’t discard the draft. Check folder access and try again.";
            return false;
        }
        dirty = false;
        return true;
    }

    void EndEdit()
    {
        if (dirty)
        {
            try { setup.ForgetDraft(); }
            catch (Exception ex) { setup.Log.Fail(Operation.WorkspaceSettings, ex); }
        }
        editing = null;
        dirty = false;
        Title = "D3TownPortal";
    }

    void Prompt(string title, string description, string primary, Action accept, Action discard, bool leaving = false, bool exiting = false)
    {
        prompting = true;
        var focused = FocusManager?.GetFocusedElement() as Control;
        void Finish(Action action)
        {
            prompting = false;
            dismissPrompt = null;
            display.Page = frame;
            display.Offset = default;
            focused?.Focus(NavigationMethod.Tab);
            action();
        }
        var first = Button(primary, () => Finish(accept), true);
        var choices = Stack(10, first);
        if (leaving) dismissPrompt = () => Finish(accept);
        if (exiting) choices.Children.Add(Button("Keep draft & exit", () =>
        {
            Finish(() =>
            {
                if (!Checkpoint()) { HideSettings(false); return; }
                // A staged folder becomes a regular pack folder on recovery.
                pendingInstall = null;
                editing = null;
                dirty = false;
                Close();
            });
        }));
        choices.Children.Add(Button(leaving ? "Discard changes" : "Discard draft", () => Finish(discard)));
        var card = Panel(Stack(16, Text(setup.Current.Name + "   /   " + title, 15, Bright, true),
            Text(leaving ? "Unsaved changes" : "Resume your draft?", 28, Bright, true),
            Text(description, 16, Muted), choices));
        card.MaxWidth = 490;
        card.VerticalAlignment = VerticalAlignment.Center;
        display.Page = new ScrollViewer { Content = new Border { Padding = new Thickness(24), Child = card } };
        display.Offset = default;
        first.Focus(NavigationMethod.Tab);
    }

    bool Guard(Action proceed, bool exiting = false)
    {
        if (prompting) { BringForward(); return true; }
        if (!dirty) return false;
        if (exiting) BringForward();
        Prompt(Label(ActiveEditor), exiting
            ? "Keep a local draft to resume next time, or return to the editor to save your changes."
            : "Leaving this page will discard your edits. Return to the editor to save them.",
            "Keep editing", () => { }, () => { if (DiscardDraft()) { EndEdit(); proceed(); } }, true, exiting);
        return true;
    }

    void OpenWorkspace(Section destination)
    {
        section = destination;
        consoleTab = false;
        void Start() => ShowPage(plan.Page);
        (Editor Editor, Plan Changes, DateTime Updated)? recovery;
        try { recovery = setup.ReadDraft(plan); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            setup.Log.Fail(Operation.WorkspaceSettings, ex);
            Start();
            message.Text = "The draft was unreadable or the workspace changed. Using saved settings.";
            return;
        }
        if (recovery is not { } draft) { Start(); return; }
        void Offer(string description) => Prompt(Label(draft.Editor), description,
            "Resume draft", () =>
            {
                section = draft.Editor switch
                {
                    Editor.Installation => Section.Setup,
                    Editor.Packs => Section.Packs,
                    _ => Section.Sources
                };
                consoleTab = draft.Editor == Editor.Console;
                editing = draft.Changes;
                Start();
            }, () =>
            {
                if (DiscardDraft()) Start();
                else Offer(message.Text!);
            });
        Offer($"Last edited {draft.Updated:g}. Review your changes before applying them. Your saved settings are still active.");
    }
}
