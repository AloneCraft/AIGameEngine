using System.Security.Cryptography;
using System.Diagnostics;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

/// <summary>作業用コースに配置済みの三角形を別の元ファイルに差し替え、別プロセスで再読込する。</summary>
internal sealed class CourseReleaseAssetProbe(WorkspaceOptions Options, string Replacement, bool Reopen, bool Play) : Application {
    protected override void OnLaunched(LaunchActivatedEventArgs args) {
        Resources.MergedDictionaries.Add(new XamlControlsResources());
        const string game = "FirstPerson Course";
        var page = new StudioPage(Options, game);
        var window = new Window { Content = page };
        page.Loaded += async (_, _) => {
            try {
                await Verify(page, game);
            } catch (Exception error) {
                Console.Error.WriteLine(error);
                Environment.ExitCode = 1;
            } finally {
                page.Stop();
                // Keep the UI dispatcher alive while the cancelled build terminates its child processes.
                using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                while (!page.IsEnabled && !shutdown.IsCancellationRequested) { await Task.Delay(50); }
                Exit();
                GC.KeepAlive(window);
            }
        };
        window.Activate();
    }

    private async Task Verify(StudioPage page, string game) {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var workspace = Options.Open();
        const string sourceId = "3546a4022b00410f26444de6";
        const string childId = "04518251b5c9e271b92070b2";
        AssetSource Source() => workspace.ImportedAssets(game).Single(source => source.Id == sourceId);
        ImportedAsset Mesh() => Source().Children.Single(child => child.Id == childId);
        var level = workspace.TemplateStartupScene("FirstPerson");
        var initialScene = workspace.Read(game, level);
        var relative = Mesh().AssetPath ?? throw new InvalidDataException("配置メッシュのパスがありません。");
        var meshFile = Path.Combine(workspace.GameDirectory(game), relative);
        string Hash() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(meshFile)));
        var initialHash = Hash();
        var tree = (StackPanel)page.FindName("AssetTree");
        var toggle = (ToggleButton)page.FindName("AssetLibraryToggle");
        await Find(() => Equals(((ComboBox)page.FindName("GamesBox")).SelectedItem, game) ? page : null);
        if (toggle.IsChecked != true) { ((IToggleProvider)new ToggleButtonAutomationPeer(toggle)).Toggle(); }
        var sourceName = Path.GetFileName(Source().Path);
        ((TextBox)page.FindName("FileSearch")).Text = sourceName;
        var group = await Find(() => tree.Children.OfType<Expander>().SingleOrDefault(item =>
            Equals(item.Header, sourceName) || item.Header?.ToString()?.StartsWith(sourceName + " ·", StringComparison.Ordinal) == true));
        group.IsExpanded = true;
        if (!Reopen) {
            Click(((StackPanel)group.Content).Children.OfType<Button>().Single(button => Equals(button.Content, "差し替え元を選ぶ")));
            var box = await Find(() => PopupElements().OfType<TextBox>().FirstOrDefault());
            box.Text = Path.GetFullPath(Replacement);
            Click(await Find(() => PopupElements().OfType<Button>().FirstOrDefault(button => Equals(button.Content, "差し替える") && button.IsEnabled)));
            while (!string.Equals(Source().Path, Path.GetFullPath(Replacement), StringComparison.OrdinalIgnoreCase) || Hash() == initialHash) {
                timeout.Token.ThrowIfCancellationRequested();
                await Task.Delay(70);
            }
        }
        if (!string.Equals(Source().Path, Path.GetFullPath(Replacement), StringComparison.OrdinalIgnoreCase)
            || Mesh().AssetPath != relative || workspace.Read(game, level) != initialScene
            || !initialScene.Text.Contains(relative, StringComparison.Ordinal)) {
            throw new InvalidDataException("差し替え後のシーンまたは元ファイル・メッシュ参照が一致しません。");
        }
        Console.WriteLine($"reopen={Reopen} source={Source().Id} child={Mesh().Id} path={relative} mesh={Hash()} scene={initialScene.Revision}");
        if (Play) {
            var report = Environment.GetEnvironmentVariable("CGE_AUTOMATION_REPORT");
            if (string.IsNullOrWhiteSpace(report) || File.Exists(report)) { throw new InvalidOperationException("新しいゲーム実行レポートの出力先を指定してください。"); }
            var status = (TextBlock)page.FindName("Status");
            long progress = Stopwatch.GetTimestamp();
            var gameDirectory = workspace.GameDirectory(game);
            using var files = new FileSystemWatcher(gameDirectory) { IncludeSubdirectories = true };
            void Progress(object sender, FileSystemEventArgs e) {
                if (e.Name is null) { return; }
                var directory = e.Name.Split(Path.DirectorySeparatorChar)[0];
                if (directory is "bin" or "obj") { Interlocked.Exchange(ref progress, Stopwatch.GetTimestamp()); }
            }
            files.Changed += Progress;
            files.Created += Progress;
            files.Renamed += Progress;
            files.EnableRaisingEvents = true;
            Click((Button)page.FindName("RunGameButton"));
            await Task.Yield();
            while (!page.IsEnabled) {
                if (Stopwatch.GetElapsedTime(Interlocked.Read(ref progress)) > TimeSpan.FromMinutes(8)) {
                    throw new TimeoutException("Studio のビルド出力が8分間更新されませんでした。" + status.Text);
                }
                await Task.Delay(150);
            }
            if (status.Text != "Windows ゲームを起動しました") {
                throw new InvalidOperationException(status.Text + "\n" + ((TextBox)page.FindName("Inspector")).Text);
            }
            Console.WriteLine($"{status.Text} · {Playtest.AssemblyPath(workspace,game)} · {level} · {initialScene.Revision}");
            using var render = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            while (!File.Exists(report)) { await Task.Delay(100, render.Token); }
        }

        IEnumerable<DependencyObject> PopupElements() => VisualTreeHelper.GetOpenPopupsForXamlRoot(page.XamlRoot)
            .SelectMany(popup => Elements(popup.Child));
        async Task<T> Find<T>(Func<T?> get) where T : class {
            while (true) {
                if (get() is { } item) { return item; }
                if (timeout.IsCancellationRequested) { throw Failure(); }
                await Task.Delay(60);
            }
        }
        TimeoutException Failure() => new($"Studio の操作がタイムアウトしました。ゲーム {((ComboBox)page.FindName("GamesBox")).SelectedItem}, 素材タブ {toggle.IsChecked}, 状態 {((TextBlock)page.FindName("Status")).Text}, 一覧 {string.Join(", ", tree.Children.OfType<Expander>().Select(row => row.Header))}, ダイアログ {string.Join(", ", PopupElements().OfType<Button>().Select(button => button.Content))}");
        static void Click(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
    }

    private static IEnumerable<DependencyObject> Elements(DependencyObject root) {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            foreach (var element in Elements(VisualTreeHelper.GetChild(root, i))) { yield return element; }
        }
    }
}
