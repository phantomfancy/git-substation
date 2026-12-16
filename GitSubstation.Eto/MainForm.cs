using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Core;
using GitSubstation.Desktop;
using static GitSubstation.EtoGui.UiLanguage;

namespace GitSubstation.EtoGui;

internal sealed class MainForm : Form
{
    private readonly UiLanguage _language = new();
    private Tools _tools = new();
    private Repository? _repository;

    private readonly RadioButton _fromSvn = new() { Text = "SVN", Checked = true };
    private readonly RadioButton _fromGit;
    private readonly TableLayout _source;
    private readonly TextBox _svnName = new() { Text = "svn", Width = 100 };
    private readonly TextBox _gitName = new() { Text = "origin", Width = 100 };
    private readonly TextBox _svnUrl = new();
    private readonly TextBox _gitUrl = new();
    private readonly TextBox _location = new();
    private readonly Command _browse;
    private readonly Command _history;
    private readonly Command _remove;
    private (string English, string Chinese) _message = ("", "");
    private readonly Label _status = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        Wrap = WrapMode.None,
        Trimming = TextTrimming.CharacterEllipsis
    };
    private readonly StackLayout _rows = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly List<BranchLine> _lines = [];

    private BranchLine? Primary => _lines.FirstOrDefault(line => line.Primary.Checked);
    private bool FromGit => _repository == null && _fromGit.Checked;
    private Remote Svn => new(_svnName.Text.Trim(), GitSvnConfigurator.SvnUrl(_svnUrl.Text.Trim()).TrimEnd('/'));
    private Remote Git => new(_gitName.Text.Trim(), _gitUrl.Text.Trim());

    public MainForm()
    {
        ClientSize = new Size(820, 400);
        MinimumSize = new Size(720, 400);
        int gap = (int)Math.Round(8 * LogicalPixelSize);
        Padding = new Padding(gap * 2, gap + gap / 2);
        _rows.Spacing = gap;

        var scroll = new Scrollable
        {
            Border = BorderType.None,
            ExpandContentHeight = false,
            Content = _rows
        };

        var repositories = new ButtonMenuItem();
        var branchesMenu = new ButtonMenuItem();
        var tools = new ButtonMenuItem();
        var chinese = new RadioMenuItem { Text = "简体中文" };
        var english = new RadioMenuItem(chinese) { Text = "English" };
        var language = new ButtonMenuItem { Items = { chinese, english } };
        chinese.Click += (_, _) => ChangeLanguage("zh");
        english.Click += (_, _) => ChangeLanguage("en");
        _language.Changed += () =>
        {
            repositories.Text = Translate("Repository", "仓库");
            branchesMenu.Text = Translate("Branch", "分支");
            tools.Text = Translate("Tools", "工具");
            language.Text = Translate("Language", "语言");
            chinese.Checked = _tools.Language != "en";
            english.Checked = _tools.Language == "en";
        };

        var about = new ButtonMenuItem((_, _) => ShowAbout());
        Menu = new MenuBar
        {
            Items = { repositories, branchesMenu, tools, language },
            AboutItem = about
        };
        _language.Changed += () => about.Text = Translate("About GitSubstation", "关于 GitSubstation");
        if (!OperatingSystem.IsMacOS())
        {
            var help = Menu.HelpMenu;
            _language.Changed += () => help.Text = Translate("Help", "帮助");
        }

        ToolBar = new ToolBar { TextAlign = ToolBarTextAlign.Right };
        AddCommand(repositories, "New", ("New", "新建"), ("New Repository", "新建仓库"),
            (_, _) => NewRepository());
        AddCommand(repositories, "Open", ("Open", "打开"), ("Open Repository…", "打开仓库…"),
            async (_, _) =>
            {
                string? path = PickFolder();
                if (path != null)
                {
                    await RunAsync(() => OpenAsync(path));
                }
            });
        _browse = AddCommand(repositories, "Browse", ("Folder", "目录"), ("Select Local Folder…", "选择本地目录…"),
            (_, _) => _location.Text = PickFolder() ?? _location.Text);

        ToolBar.Items.Add(new SeparatorToolItem());
        var querySvn = AddCommand(branchesMenu, "Svn", ("SVN", "SVN 分支"), ("Find SVN Branches…", "查询 SVN 分支…"),
            (_, _) => PickBranches(true));
        var queryGit = AddCommand(branchesMenu, "Git", ("Git", "Git 分支"), ("Select Git Branches…", "选择 Git 分支…"),
            (_, _) => PickBranches(false));
        _history = AddCommand(branchesMenu, "History", ("History", "历史"), ("Fill from History", "从历史填入"),
            (_, _) => FillHistory());

        branchesMenu.Items.Add(new SeparatorMenuItem());
        ToolBar.Items.Add(new SeparatorToolItem());
        var add = AddCommand(branchesMenu, "Add", ("Add", "添加分支"), ("Add Branch", "添加分支"),
            (_, _) =>
            {
                AddLine().Local.Focus();
                scroll.ScrollPosition = new Point(0, scroll.ScrollSize.Height);
            });
        _remove = AddCommand(branchesMenu, "Remove", ("Remove", "移除映射"), ("Remove Mapping…", "移除分支映射…"),
            (_, _) => ChooseLineToRemove());

        ToolBar.Items.Add(new SeparatorToolItem());
        var export = AddCommand(tools, "Export", ("Export", "导出"), ("Export Script…", "导出脚本…"),
            (_, _) => Export());
        var run = AddCommand(tools, "Run", ("Run", "执行"), ("Run Now", "直接执行"),
            async (_, _) => await RunAsync(ConfigureAsync));

        tools.Items.Add(new SeparatorMenuItem());
        ToolBar.Items.Add(new SeparatorToolItem());
        AddCommand(tools, "Settings", ("Settings", "设置"), ("Tool Settings…", "工具配置…"),
            (_, _) =>
            {
                using var dialog = new SettingsDialog(_tools);
                _tools = dialog.ShowModal(this) ?? _tools;
            });

        _fromGit = _language.Caption(new RadioButton(_fromSvn), "Git remote", "Git 远端");
        _source = TableLayout.Horizontal(gap, LabelFor("Source", "来源"), _fromSvn, _fromGit, null);

        var repository = new TableLayout
        {
            Spacing = new Size(gap, gap),
            Rows =
            {
                new TableRow(LabelFor("SVN"), _svnName, new TableCell(_svnUrl, true),
                    _language.Caption(new Button { Command = querySvn }, "Find…", "查询分支")),
                new TableRow(LabelFor("Git"), _gitName, _gitUrl,
                    _language.Caption(new Button { Command = queryGit }, "Select…", "选择分支"))
            }
        };
        var local = TableLayout.Horizontal(gap, LabelFor("Local", "本地"), new TableCell(_location, true),
            _language.Caption(new Button { Command = _browse }, "Browse…", "浏览…"));

        var header = BranchLine.Header(gap, _language);
        // Match the column widths when a vertical scrollbar takes up part of the viewport.
        _rows.SizeChanged += (_, _) =>
        {
            int gutter = Math.Max(0, scroll.Width - _rows.Width);
            header.Padding = new Padding(0, 0, (int)Math.Round(gutter * LogicalPixelSize), 0);
        };
        var mappings = new Label { VerticalAlignment = VerticalAlignment.Center, Font = SystemFonts.Default() };
        var addBranch = new Button { Command = add, Font = SystemFonts.Default() };
        var branches = new GroupBox
        {
            Padding = new Padding(gap, 0, gap, gap),
            Content = new StackLayout
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Spacing = gap / 2,
                Items =
                {
                    TableLayout.Horizontal(gap,
                        _language.Caption(mappings, "Branch mappings", "分支映射"),
                        _language.Caption(addBranch, "+ Add branch", "＋ 添加分支"), null),
                    header,
                    new StackLayoutItem(scroll, true)
                }
            }
        };
        Content = new StackLayout
        {
            Spacing = gap,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Items =
            {
                _source,
                repository,
                local,
                new StackLayoutItem(branches, true),
                TableLayout.Horizontal(gap, new TableCell(_status, true),
                    _language.Caption(new Button { Command = export }, "Export script…", "导出脚本…"),
                    _language.Caption(new Button { Command = run }, "Run now", "直接执行"))
            }
        };

        _fromGit.CheckedChanged += (_, _) => SourceChanged();
        NewRepository();
        try
        {
            _tools = Tools.Load();
        }
        catch (Exception ex)
        {
            Report(ex.Message);
        }
        _language.Changed += RefreshRepositoryText;
        _language.Changed += ShowStatus;
        _language.Apply(_tools.Language);
    }

    private Command AddCommand(ButtonMenuItem menu, string icon, (string English, string Chinese) caption,
        (string English, string Chinese) title, EventHandler<EventArgs> execute)
    {
        var command = new Command(execute)
        {
            Image = Bitmap.FromResource($"GitSubstation.Eto.Icons.{icon}.png", typeof(MainForm)).WithSize(16, 16)
        };
        var item = new ButtonMenuItem(command);
        var button = new ButtonToolItem(command);
        menu.Items.Add(item);
        ToolBar.Items.Add(button);
        _language.Changed += () =>
        {
            item.Text = Translate(title.English, title.Chinese);
            button.ToolTip = item.Text;
            button.Text = Translate(caption.English, caption.Chinese);
        };
        return command;
    }

    private Label LabelFor(string english, string? chinese = null) =>
        _language.Caption(new Label { Width = 48, VerticalAlignment = VerticalAlignment.Center }, english, chinese ?? english);

    private void ShowAbout()
    {
        int gap = (int)Math.Round(8 * LogicalPixelSize);
        string? version = typeof(MainForm).Assembly.GetName().Version?.ToString(3);
        string description = Translate("Configure git-svn branch mappings and export setup scripts.",
            "配置 git-svn 分支映射，导出配置脚本。");
        var close = new Button { Text = Translate("OK", "确定") };
        using var dialog = new Dialog
        {
            Title = Translate("About GitSubstation", "关于 GitSubstation"),
            Padding = new Padding(gap * 2),
            DefaultButton = close,
            AbortButton = close,
            Content = new StackLayout
            {
                Spacing = gap,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Items =
                {
                    new Label { Text = $"GitSubstation  {version}", Font = SystemFonts.Bold() },
                    new Label { Text = description, Wrap = WrapMode.None },
                    TableLayout.Horizontal(gap, null, close)
                }
            }
        };
        close.Click += (_, _) => dialog.Close();
        dialog.ShowModal(this);
    }

    private void ChangeLanguage(string language)
    {
        if (language == _tools.Language)
        {
            return;
        }

        try
        {
            Tools updated = Tools.Load() with { Language = language };
            updated.Save();
            _tools = updated;
        }
        catch (Exception ex)
        {
            Report(ex.Message);
        }

        _language.Apply(_tools.Language);
    }

    private void RefreshRepositoryText()
    {
        if (_repository == null)
        {
            Title = Translate("GitSubstation · New Repository", "GitSubstation · 新建仓库");
            return;
        }

        foreach (BranchLine line in _lines)
        {
            if (line.Original != null && _repository.Candidates.TryGetValue(line.Original.Local, out string? url))
            {
                line.SvnBranch.ToolTip = url;
                line.SvnBranch.PlaceholderText = Translate("History · ", "历史 · ") + url;
            }
        }
    }

    private void Report(string english, string? chinese = null)
    {
        _message = (english, chinese ?? english);
        ShowStatus();
    }

    private void ShowStatus()
    {
        string message = Translate(_message.English, _message.Chinese);
        _status.ToolTip = message;
        _status.Text = message.Split('\n').FirstOrDefault(line => line.StartsWith("Error from SVN,") ||
            line.StartsWith("svn: E") || line.StartsWith("fatal:") || line.StartsWith("error:")) ?? message;
    }

    private string? PickFolder()
    {
        using var dialog = new SelectFolderDialog();
        return dialog.ShowDialog(this) == DialogResult.Ok ? dialog.Directory : null;
    }

    private void NewRepository()
    {
        _repository = null;
        _location.ReadOnly = false;
        _source.Visible = true;
        _fromSvn.Checked = true;
        _svnName.Text = "svn";
        _gitName.Text = "origin";
        _svnUrl.Text = _gitUrl.Text = "";
        ClearTarget();
        SetControlsEnabled(true);
        Report("");
        RefreshRepositoryText();
    }

    private void ClearTarget()
    {
        _location.Text = "";
        _rows.Items.Clear();
        _lines.Clear();
        AddLine();
    }

    private void SourceChanged()
    {
        if (_lines.Count != 1 || _repository != null)
        {
            return;
        }

        BranchLine line = _lines[0];
        if (line.LocalName is "" or "main" && line.SvnPath == "" && line.TrackingRef == "" && line.GitName == "")
        {
            line.LocalName = FromGit ? "" : "main";
        }
    }

    private async Task OpenAsync(string path)
    {
        Repository repo = await Task.Run(() => new GitSvnConfigurator(_tools).Open(path));
        _repository = repo;
        Title = "GitSubstation · " + Path.GetFileName(repo.Directory);
        _source.Visible = false;
        _location.Text = repo.Directory;
        _location.ReadOnly = true;
        Remote? svn = repo.SvnRemotes.FirstOrDefault();
        Remote? git = repo.GitRemotes.FirstOrDefault();
        _svnName.Text = svn?.Name ?? "svn";
        _svnUrl.Text = svn?.Url ?? "";
        _gitName.Text = git?.Name ?? "origin";
        _gitUrl.Text = git?.Url ?? "";

        _rows.Items.Clear();
        _lines.Clear();
        foreach (Branch branch in repo.Branches)
        {
            BranchLine line = AddLine(branch);
            line.Primary.Checked = branch.Local == repo.Current;
        }

        if (_lines.Count == 0)
        {
            AddLine();
        }
        RefreshRepositoryText();
        Report($"Local branches: {repo.Branches.Count}. SVN mappings: {repo.Mappings.Count}.",
            $"已读取 {repo.Branches.Count} 个本地分支，{repo.Mappings.Count} 条 SVN 映射。");
    }

    private void FillHistory()
    {
        int count = 0;
        foreach (Branch branch in _repository!.FromHistory(Svn))
        {
            BranchLine line = _lines.First(row => row.Original?.Local == branch.Local);
            if (line.SvnPath == "")
            {
                line.SvnPath = branch.Svn!.Path == "" ? "." : branch.Svn.Path;
                line.TrackingRef = branch.Svn.Tracking;
                count++;
            }
        }
        if (count == 0)
        {
            Report("No matching branches. Check the SVN URL.", "请检查 SVN 地址，未找到可填入的分支。");
        }
        else
        {
            Report($"SVN mappings filled: {count}.", $"已填入 {count} 条 SVN 映射。");
        }
    }

    private BranchLine AddLine(Branch? branch = null)
    {
        var line = new BranchLine(_lines.FirstOrDefault()?.Primary, branch, _rows.Spacing);
        _lines.Add(line);
        _rows.Items.Add(line.View);
        if (_lines.Count == 1)
        {
            line.Primary.Checked = true;
            if (_repository == null && !FromGit)
            {
                line.LocalName = "main";
            }
        }

        line.PickSvn.Click += (_, _) => PickBranches(true, line);
        line.PickGit.Click += (_, _) => PickBranches(false, line);
        line.Remove.Click += (_, _) => RemoveLine(line);
        if (branch == null)
        {
            _remove.Enabled = Content.Enabled;
        }
        return line;
    }

    private void ChooseLineToRemove()
    {
        var menu = new ContextMenu();
        for (int i = 0; i < _lines.Count; i++)
        {
            BranchLine line = _lines[i];
            if (line.Original != null)
            {
                continue;
            }

            string name = line.LocalName == "" ? line.SvnPath : line.LocalName;
            var item = new ButtonMenuItem { Text = Translate($"Row {i + 1}   {name}", $"第 {i + 1} 行   {name}") };
            item.Click += (_, _) => RemoveLine(line);
            menu.Items.Add(item);
        }
        menu.Show(this);
    }

    private void RemoveLine(BranchLine line)
    {
        _lines.Remove(line);
        _rows.Remove(line.View);
        if (line.Primary.Checked && _lines.Count > 0)
        {
            _lines[0].Primary.Checked = true;
        }
        _remove.Enabled = _lines.Any(row => row.Original == null);
    }

    private void PickBranches(bool isSvn, BranchLine? target = null)
    {
        string url = isSvn ? Svn.Url : Git.Url;
        if (url == "")
        {
            string remote = isSvn ? "SVN" : "Git";
            Report($"Enter the {remote} URL first.", $"请先填写 {remote} 地址。");
            return;
        }

        BranchLine? active = target ?? Primary;
        string current = active?.SvnPath ?? "";
        using var picker = new BranchPicker(new GitSvnConfigurator(_tools), url, isSvn,
            target == null, current == "" ? "." : current);
        if (picker.ShowModal(this) is string[] selected)
        {
            var mappings = new BranchMappings(_lines, () => AddLine());
            mappings.Apply(url, isSvn, selected, target, active, _repository == null && !FromGit);
        }
    }

    private Branch[] ReadBranches() =>
        _lines.Select(row => BranchMappings.ReadBranch(row, Svn, Git, _repository)).ToArray();

    private void Export()
    {
        using var dialog = new ExportDialog(_tools, _repository, _location.Text.Trim(), ReadBranches(),
            Primary?.LocalName ?? "", FromGit);
        if (dialog.ShowModal(this) is string file)
        {
            Report($"Exported {file}", $"已导出 {file}");
        }
    }

    private void SetControlsEnabled(bool enabled)
    {
        Content.Enabled = enabled;
        foreach (Command command in ToolBar.Items.Select(item => item.Command).OfType<Command>())
        {
            command.Enabled = enabled;
        }
        _browse.Enabled = enabled && _repository == null;
        _history.Enabled = enabled && _repository?.Candidates.Count > 0;
        _remove.Enabled = enabled && _lines.Any(row => row.Original == null);
    }

    private async Task RunAsync(Func<Task> action)
    {
        SetControlsEnabled(false);
        Report("Reading repository…", "正在读取仓库…");
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Report(ex.Message);
        }
        finally
        {
            SetControlsEnabled(true);
        }
    }

    private async Task ConfigureAsync()
    {
        string path = _location.Text.Trim();
        Branch[] branches = ReadBranches();
        string primary = Primary?.LocalName ?? "";
        bool fromGit = FromGit;
        IProgress<string> progress = new Progress<string>(name => Report("Running " + name, "正在执行 " + name));
        await Task.Run(() =>
        {
            var core = new GitSvnConfigurator(_tools);
            core.Configure(path, branches, primary, fromGit, _repository).Execute(progress.Report);
        });

        if (_repository == null)
        {
            ClearTarget();
        }
        else
        {
            await OpenAsync(path);
        }
        Report("Configuration complete.", "配置完成。");
    }
}
