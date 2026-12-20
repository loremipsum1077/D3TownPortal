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
        var mine = Button("My Packs", () => { if (browsing) Navigate(Section.Packs); }, !browsing);
        var browse = Button("Browse Packs", () => { if (!browsing) BrowsePacks(repositoryFolder); }, browsing);
        mine.IsTabStop = browsing;
        browse.IsTabStop = !browsing;
        var tabs = Row(6, mine, browse);
        if (!browsing && repositoryFolder != null) tabs.Children.Add(Button("Use samples", () => BrowsePacks(null)));
        return tabs;
    }

    void BrowsePacks(string? folder)
    {
        if (Guard(() => { Navigate(Section.Packs); BrowsePacks(folder); })) return;
        PackRepository? repository = null;
        List<Layer> installed = [];
        Run(Operation.PackCatalog, "Reading the local catalog…", token => Task.Run(() =>
        {
            try { repository = new PackRepository(folder); }
            catch (Exception ex) when (folder != null && ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw new InvalidDataException("Couldn’t load catalog.json. Check the folder or use the sample catalog. " + ex.Message, ex);
            }
            installed = Catalog.Discover(plan);
            token.ThrowIfCancellationRequested();
        }, token), () =>
        {
            EndEdit();
            repositoryFolder = folder;
            ShowCatalog(repository!, installed);
        });
    }

    void ShowCatalog(PackRepository repository, List<Layer> installed)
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
            GridOf("*,Auto", Text(repository.Name, 15, Gold, true), count), results);
        body.Children.Add(controls);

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
            var text = Stack(10, Text(pack.Title, 22, Ivory, true),
                Text($"{pack.Category}   /   {pack.Author}   /   v{pack.Version}", 14, Gold),
                Text(pack.Description), Text($"Pack ID   ·   {pack.Id}", 14, Muted),
                Text($"File   ·   {pack.File}", 14, Muted));
            text.Children.Add(Text(present
                ? "My Packs already has this ID. Installing replaces all matching copies in this workspace. The catalog version may differ from yours."
                : "TownPortal checks the file against the local catalog and previews any shared records before installing.", 14, present ? Amber : Muted));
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
                text.Children.Add(Button("Remove from workspace…", () =>
                {
                    text.Children.Clear();
                    text.Children.Add(Text($"Remove {pack.Title}?", 20, Gold, true));
                    text.Children.Add(Text($"Remove all copies of {pack.Id} from this workspace and copy remaining packs into private storage. Original folders stay untouched. You can restore the selection in Backups."));
                    Footer(Button("Back to results", Back), Button("Confirm removal", () => Remove(pack), true));
                }));
            }
            Footer(Button("Back to results", Back), Button(present ? "Review replacement" : "Review installation", () =>
            {
                Run(Operation.PackImport, "Verifying the catalog package…", token => Task.Run(() =>
                {
                    pendingInstall = repository.Prepare(setup, plan, pack, token);
                }, token), () => EditPacks(pendingInstall!.Draft));
            }, true));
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
                var details = Button("Details", () => Details(pack, present));
                AutomationProperties.SetName(details, $"Details for {pack.Title}");
                var info = Stack(4, Text(pack.Title, 17, Ivory, true),
                    Text($"{label}   ·   {pack.Author}   ·   v{pack.Version}", 13, Gold), Text(pack.Summary, 14, Muted));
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
            var validate = Button("Check catalog", () =>
                Run(Operation.PackCatalog, "Checking each package in temporary storage…",
                    token => Task.Run(() => repository.ValidateAll(token), token),
                    () => message.Text = $"Verified {repository.Packs.Count} packages. Your workspace is unchanged."));
            validate.IsEnabled = repository.Packs.Count > 0;
            Footer(actions, Row(6, validate, Button("Refresh", () => BrowsePacks(repositoryFolder))));
        }
        search.TextChanged += (_, _) => { page = 0; Render(); };
        category.SelectionChanged += (_, _) => { page = 0; Render(); };
        ListFooter();
        Render();
    }
}
