using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    string? repositoryFolder;

    Control PackTabs(bool browsing)
    {
        var mine = Choice("My Packs", () => { if (browsing) Navigate(Section.Packs); }, !browsing);
        var browse = Choice("Browse Packs", () => { if (!browsing) BrowsePacks(repositoryFolder); }, browsing);
        mine.IsTabStop = browsing;
        browse.IsTabStop = !browsing;
        var tabs = Row(6, mine, browse);
        if (!browsing)
        {
            tabs.Children.Add(Button("Roll back packs", PackHistory));
            if (repositoryFolder != null) tabs.Children.Add(Button("Samples", () => BrowsePacks(null)));
        }
        return tabs;
    }

    void BrowsePacks(string? folder, bool earlier = false)
    {
        if (Guard(() => { Navigate(Section.Packs); BrowsePacks(folder, earlier); })) return;
        PackRepository? repository = null;
        List<Layer> installed = [];
        Dictionary<string, PackVersion> versions = [];
        Run(Operation.PackCatalog, "Reading the local catalog…", token => Task.Run(() =>
        {
            try { repository = new PackRepository(folder, earlier); }
            catch (Exception ex) when (folder != null && ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw new InvalidDataException("Couldn’t load catalog.json. Check the folder or use the sample catalog. " + ex.Message, ex);
            }
            installed = Catalog.Discover(plan);
            versions = PackVersion.Read(plan, installed);
            token.ThrowIfCancellationRequested();
        }, token), () =>
        {
            EndEdit();
            repositoryFolder = folder;
            ShowCatalog(repository!, installed, versions);
        });
    }

    void ShowCatalog(PackRepository repository, List<Layer> installed, Dictionary<string, PackVersion> versions)
    {
        body.Children.Clear();
        scroll.Offset = default;
        Heading("Data Packs", "Community packs", repository.Sample
            ? "Try sample data offline. Review each pack before it changes your workspace."
            : "Local catalog. Only install packs from authors you trust.");
        var tabs = PackTabs(true);
        body.Children.Add(tabs);
        var search = new TextBox { PlaceholderText = "Search packs or authors", MinHeight = 38 };
        AutomationProperties.SetName(search, "Search packs or authors");
        var category = new ComboBox { ItemsSource = new[] { "All categories" }.Concat(
            repository.Packs.Select(p => p.Category).Distinct().Order()).ToArray(), SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(category, "Filter by category");
        var results = Stack(9);
        var count = Text("", 13, Muted);
        AutomationProperties.SetLiveSetting(count, AutomationLiveSetting.Polite);
        var page = 0;
        const int size = 10;
        var controls = Stack(10, GridOf("*,10,170", search, new Border(), category),
            GridOf("*,Auto", Text(repository.Name, 15, Bright, true), count), results);
        var updates = repository.Packs.Where(p => repository.Newer(p, versions)).ToArray();
        if (updates.Length > 0)
            controls.Children.Insert(0, GridOf("*,Auto",
                Text(updates.Length == 1 ? "1 update available" : $"{updates.Length} updates available", 15, Sky, true),
                Button("Update all", () => Preview(updates), true)));
        body.Children.Add(controls);

        void Preview(Listing[] roots)
        {
            Run(Operation.PackImport, "Checking versions, dependencies and package files…", token => Task.Run(() =>
            {
                pendingInstall = repository.PrepareBatch(setup, plan, roots, token);
            }, token), () => EditPacks(pendingInstall!.Draft));
        }

        string? Blocked(Listing item)
        {
            try { repository.Resolve([item], installed, versions, plan.Version); return null; }
            catch (InvalidDataException e) { return e.Message; }
        }

        void Remove(Listing pack)
        {
            Run(Operation.PackRemoval, "Saving the remaining packs…", token => Task.Run(() =>
            {
                using var change = PackInstall.Without(setup, plan, pack.Id, token);
                change.Commit(setup, token);
            }, token), () =>
            {
                ReloadWorkspace(Section.Packs);
                message.Text = "Pack removed from this workspace. Undo in Backups.";
            });
        }

        void Details(Listing pack, bool present)
        {
            controls.IsVisible = false;
            tabs.IsVisible = false;
            scroll.Offset = default;
            var text = Stack(10, Text(pack.Title, 22, Bright, true),
                Text($"{pack.Category}   /   {pack.Author}   /   v{pack.Version}", 14, Muted),
                Text(pack.Description), Text($"Pack ID   ·   {pack.Id}", 14, Muted),
                Text($"File   ·   {pack.File}", 14, Muted));
            var newer = repository.Newer(pack, versions);
            var problem = Blocked(pack);
            if (versions.TryGetValue(pack.Id, out var known))
                text.Children.Add(Text($"Installed v{known.Version}   /   Catalog v{pack.Version}", 15, Bright, true));
            if (pack.Changes != null) text.Children.Add(Text(pack.Changes, 14, Bright));
            foreach (var need in pack.Requires ?? [])
                text.Children.Add(Text($"Requires {need.Id} v{need.Minimum} or later. Included automatically if needed.", 14, Muted));
            if (problem != null) text.Children.Add(Text(problem, 15, Warning, true));
            else if (newer) text.Children.Add(Text("Review the update and any required packs together. Roll back from My Packs.", 14, Muted));
            else if (known?.Source == repository.Source)
                text.Children.Add(Text("This version is installed. Review a replacement to reinstall it.", 14, Muted));
            else text.Children.Add(Text(present
                ? "My Packs already has this ID. Installing replaces all matching copies in this workspace. The catalog version may differ from yours."
                : "TownPortal checks the file against the local catalog and previews any shared records before installing.", 14, present ? Warning : Muted));
            var card = Panel(text);
            body.Children.Add(card);
            void Back()
            {
                body.Children.Remove(card);
                controls.IsVisible = true;
                tabs.IsVisible = true;
                message.Text = "";
                ListFooter();
                scroll.Offset = default;
            }
            if (present)
            {
                var users = versions.Values.Where(v => v.Requires.Any(r => r.Id == pack.Id)).Select(v => v.Id).ToArray();
                if (users.Length > 0)
                    text.Children.Add(Text("Required by " + string.Join(", ", users) + ". Remove these packs first.", 14, Warning));
                else text.Children.Add(Button("Remove from workspace…", () =>
                {
                    text.Children.Clear();
                    text.Children.Add(Text($"Remove {pack.Title}?", 20, Bright, true));
                    text.Children.Add(Text($"Remove all copies of {pack.Id} from this workspace and copy remaining packs into private storage. Original folders stay untouched. You can restore the selection in Backups."));
                    Footer(Button("Back to results", Back), Button("Confirm removal", () => Remove(pack), true));
                }));
            }
            var action = Button(newer ? "Review update" : present ? "Review replacement" : "Review installation",
                () => Preview([pack]), true);
            action.IsEnabled = problem == null;
            Footer(Button("Back to results", Back), action);
        }

        void Render()
        {
            results.Children.Clear();
            var matches = repository.Packs.Where(p => p.Matches(search.Text ?? "") &&
                (category.SelectedIndex <= 0 || p.Category == category.SelectedItem as string)).ToArray();
            count.Text = $"{matches.Length} of {repository.Packs.Count} packs";
            if (matches.Length == 0) results.Children.Add(Text("No matching packs. Try another search or category.", 14, Muted));
            foreach (var pack in matches.Skip(page * size).Take(size))
            {
                var copies = installed.Where(l => l.Pack.Error == null && l.Pack.Name == pack.Id).ToArray();
                var present = copies.Length > 0;
                var label = present ? copies.Any(l => l.Enabled) ? "Enabled" : "Disabled" : pack.Category;
                var current = versions.GetValueOrDefault(pack.Id);
                if (current != null)
                {
                    label += $" v{current.Version}";
                    if (repository.Newer(pack, versions)) label += $"  →  v{pack.Version} available";
                    else if (current.Source != repository.Source) label += "  ·  Different catalog";
                }
                else if (present) label += "  ·  Local version unknown";
                else label += $"  ·  v{pack.Version}";
                if (pack.Receipt(repository.Source).Incompatible(plan.Version) != null) label += "  ·  Incompatible";
                var details = Button("Details", () => Details(pack, present));
                AutomationProperties.SetName(details, $"Details for {pack.Title}");
                var info = Stack(4, Text(pack.Title, 17, Bright, true),
                    Text($"{label}   ·   {pack.Author}", 13, Muted), Text(pack.Summary, 14, Muted));
                var card = Panel(GridOf("*,12,Auto", info, new Border(), details));
                card.Padding = new Thickness(16, 12);
                results.Children.Add(card);
            }
            if (matches.Length > size)
            {
                var prev = Button("Previous", () => { page--; Render(); scroll.Offset = default; });
                var next = Button("Next", () => { page++; Render(); scroll.Offset = default; });
                prev.IsEnabled = page > 0;
                next.IsEnabled = (page + 1) * size < matches.Length;
                results.Children.Add(Row(8, prev, Text($"Page {page + 1}"), next));
            }
        }
        void ListFooter()
        {
            var choose = Button("Open catalog…", async () =>
            {
                try
                {
                    var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                        { Title = "Choose a local folder containing catalog.json" });
                    if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path && controls.IsAttachedToVisualTree())
                        BrowsePacks(path);
                }
                catch (Exception ex) { setup.Log.Fail(Operation.PackCatalog, ex); message.Text = "Couldn’t open this folder."; }
            });
            var actions = Row(6, choose);
            if (!repository.Sample) actions.Children.Add(Button("Use samples", () => BrowsePacks(null)));
            else actions.Children.Add(Button(repository.Earlier ? "Latest samples" : "Earlier samples",
                () => BrowsePacks(null, !repository.Earlier)));
            var validate = Button("Check catalog", () =>
                Run(Operation.PackCatalog, "Checking each package in temporary storage…",
                    token => Task.Run(() => repository.ValidateAll(token), token),
                    () => message.Text = $"Verified {repository.Packs.Count} packages. Your workspace is unchanged."));
            validate.IsEnabled = repository.Packs.Count > 0;
            foreach (var button in actions.Children.OfType<Button>().Append(validate))
                button.Padding = new Thickness(9, 10);
            Footer(actions, Row(6, validate, Button("Refresh", () => BrowsePacks(repositoryFolder, repository.Earlier))));
        }
        search.TextChanged += (_, _) => { page = 0; Render(); };
        category.SelectionChanged += (_, _) => { page = 0; Render(); };
        ListFooter();
        Render();
    }
}
