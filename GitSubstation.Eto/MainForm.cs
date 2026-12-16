using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Core;
using GitSubstation.Desktop;

namespace GitSubstation.EtoGui;

internal sealed class MainForm : Form
{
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

        var create = CreateCommand("New", "新建", "新建仓库", (_, _) => NewRepository());
        var open = CreateCommand("Open", "打开", "打开仓库…", async (_, _) =>
        {
            string? path = PickFolder();
            if (path != null)
            {
                await RunAsync(() => OpenAsync(path));
            }
        });
        _browse = CreateCommand("Browse", "目录", "选择本地目录…", (_, _) => _location.Text = PickFolder() ?? _location.Text);
        var querySvn = CreateCommand("Svn", "SVN 分支", "查询 SVN 分支…", (_, _) => PickBranches(true));
        var queryGit = CreateCommand("Git", "Git 分支", "选择 Git 分支…", (_, _) => PickBranches(false));
        _history = CreateCommand("History", "历史", "从历史填入", (_, _) => FillHistory());
        var add = CreateCommand("Add", "添加分支", "添加分支", (_, _) =>
        {
            AddLine().Local.Focus();
            scroll.ScrollPosition = new Point(0, scroll.ScrollSize.Height);
        });
        _remove = CreateCommand("Remove", "移除映射", "移除分支映射…", (_, _) => ChooseLineToRemove());
        var export = CreateCommand("Export", "导出", "导出脚本…", (_, _) => Export());
        var run = CreateCommand("Run", "执行", "直接执行", async (_, _) => await RunAsync(ConfigureAsync));
        var settings = CreateCommand("Settings", "设置", "工具配置…", (_, _) =>
        {
            using var dialog = new SettingsDialog(_tools);
            _tools = dialog.ShowModal(this) ?? _tools;
        });

        Menu = new MenuBar
        {
            Items =
            {
                new ButtonMenuItem { Text = "仓库", Items = { create, open, _browse } },
                new ButtonMenuItem
                {
                    Text = "分支",
                    Items = { querySvn, queryGit, _history, new SeparatorMenuItem(), add, _remove }
                },
                new ButtonMenuItem { Text = "工具", Items = { export, run, new SeparatorMenuItem(), settings } }
            }
        };
        ToolBar = new ToolBar
        {
            TextAlign = ToolBarTextAlign.Right,
            Items =
            {
                create, open, _browse, new SeparatorToolItem(),
                querySvn, queryGit, _history, new SeparatorToolItem(),
                add, _remove, new SeparatorToolItem(),
                export, run, new SeparatorToolItem(), settings
            }
        };

        _fromGit = new RadioButton(_fromSvn) { Text = "Git 远端" };
        _source = TableLayout.Horizontal(gap, LabelFor("来源"), _fromSvn, _fromGit, null);

        var repository = new TableLayout
        {
            Spacing = new Size(gap, gap),
            Rows =
            {
                new TableRow(LabelFor("SVN"), _svnName, new TableCell(_svnUrl, true),
                    new Button { Text = "查询分支", Command = querySvn }),
                new TableRow(LabelFor("Git"), _gitName, _gitUrl,
                    new Button { Text = "选择分支", Command = queryGit })
            }
        };
        var local = TableLayout.Horizontal(gap, LabelFor("本地"), new TableCell(_location, true),
            new Button { Text = "浏览…", Command = _browse });

        var header = BranchLine.Header(gap);
        // Match the column widths when a vertical scrollbar takes up part of the viewport.
        _rows.SizeChanged += (_, _) =>
        {
            int gutter = Math.Max(0, scroll.Width - _rows.Width);
            header.Padding = new Padding(0, 0, (int)Math.Round(gutter * LogicalPixelSize), 0);
        };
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
                        new Label { Text = "分支映射", VerticalAlignment = VerticalAlignment.Center },
                        new Button { Text = "＋ 添加分支", Command = add }, null),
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
                    new Button { Text = "导出脚本…", Command = export },
                    new Button { Text = "直接执行", Command = run })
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
    }

    private static Command CreateCommand(string icon, string text, string title, EventHandler<EventArgs> execute) =>
        new(execute)
        {
            MenuText = title,
            ToolBarText = text,
            ToolTip = title,
            Image = Bitmap.FromResource($"GitSubstation.Eto.Icons.{icon}.png", typeof(MainForm)).WithSize(16, 16)
        };

    private static Label LabelFor(string text) =>
        new() { Text = text, Width = 42, VerticalAlignment = VerticalAlignment.Center };

    private void Report(string message)
    {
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
        Title = "GitSubstation · 新建仓库";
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
            if (repo.Candidates.TryGetValue(branch.Local, out string? url))
            {
                line.SvnBranch.PlaceholderText = "历史 · " + url;
                line.SvnBranch.ToolTip = url;
            }
        }

        if (_lines.Count == 0)
        {
            AddLine();
        }
        Report($"已读取 {repo.Branches.Count} 个本地分支，{repo.Mappings.Count} 条 SVN 映射。");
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
        Report(count == 0 ? "请检查 SVN 地址，未找到可填入的分支。" : $"已填入 {count} 条 SVN 映射。");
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
            var item = new ButtonMenuItem { Text = $"第 {i + 1} 行   {name}" };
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
            Report(isSvn ? "请先填写 SVN 地址。" : "请先填写 Git 地址。");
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
            Report($"已导出 {file}");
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
        Report("正在读取仓库…");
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
        IProgress<string> progress = new Progress<string>(name => Report("正在执行 " + name));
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
        Report("配置完成。");
    }
}
