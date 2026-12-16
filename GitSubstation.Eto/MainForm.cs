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
    private readonly Button _browse = new() { Text = "浏览…" };
    private readonly Button _history = new() { Text = "从历史填入", Visible = false };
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
        MinimumSize = new Size(720, 350);
        int gap = (int)Math.Round(8 * LogicalPixelSize);
        Padding = new Padding(gap * 2, gap + gap / 2);
        _rows.Spacing = gap;

        var create = new Button { Text = "新建" };
        var open = new Button { Text = "打开…" };
        var settings = new Button { Text = "工具配置" };
        var querySvn = new Button { Text = "查询分支" };
        var queryGit = new Button { Text = "选择分支" };
        var add = new Button { Text = "＋ 添加分支" };
        var export = new Button { Text = "导出脚本…" };
        var run = new Button { Text = "直接执行" };
        _fromGit = new RadioButton(_fromSvn) { Text = "Git 远端" };
        _source = TableLayout.Horizontal(gap, LabelFor("来源"), _fromSvn, _fromGit);
        _source.Padding = new Padding(gap * 2, 0, 0, 0);
        var toolbar = TableLayout.Horizontal(gap, create, open, _source, null, settings);

        var repository = new TableLayout
        {
            Spacing = new Size(gap, gap),
            Rows =
            {
                new TableRow(LabelFor("SVN"), _svnName, new TableCell(_svnUrl, true), querySvn),
                new TableRow(LabelFor("Git"), _gitName, _gitUrl, queryGit)
            }
        };
        var local = TableLayout.Horizontal(gap, LabelFor("本地"), new TableCell(_location, true), _browse);

        var header = BranchLine.Header(gap);
        var scroll = new Scrollable
        {
            Border = BorderType.None,
            ExpandContentHeight = false,
            // Let the viewport set the width even when a text box contains a long branch name.
            Content = new StackLayout
            {
                Width = 0,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Items = { _rows }
            }
        };
        // Match the column widths when a vertical scrollbar takes up part of the viewport.
        _rows.SizeChanged += (_, _) =>
        {
            int gutter = Math.Max(0, scroll.Width - _rows.Width);
            header.Padding = new Padding(0, 0, (int)Math.Round(gutter * LogicalPixelSize), 0);
        };
        var branches = new GroupBox
        {
            Text = "分支映射",
            Padding = new Padding(gap, gap / 2, gap, gap),
            Content = new StackLayout
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Spacing = gap,
                Items =
                {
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
                toolbar,
                repository,
                local,
                new StackLayoutItem(branches, true),
                TableLayout.Horizontal(gap, add, _history, new TableCell(_status, true), export, run)
            }
        };

        create.Click += (_, _) => NewRepository();
        open.Click += async (_, _) =>
        {
            string? path = PickFolder();
            if (path != null)
            {
                await RunAsync(() => OpenAsync(path));
            }
        };
        settings.Click += (_, _) =>
        {
            using var dialog = new SettingsDialog(_tools);
            _tools = dialog.ShowModal(this) ?? _tools;
        };
        _browse.Click += (_, _) => _location.Text = PickFolder() ?? _location.Text;
        _fromGit.CheckedChanged += (_, _) => SourceChanged();
        querySvn.Click += (_, _) => PickBranches(true);
        queryGit.Click += (_, _) => PickBranches(false);
        add.Click += (_, _) =>
        {
            AddLine().Local.Focus();
            scroll.ScrollPosition = new Point(0, scroll.ScrollSize.Height);
        };
        _history.Click += (_, _) => FillHistory();
        export.Click += (_, _) => Export();
        run.Click += async (_, _) => await RunAsync(ConfigureAsync);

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
        _browse.Enabled = true;
        _history.Visible = false;
        _source.Visible = true;
        _fromSvn.Checked = true;
        _svnName.Text = "svn";
        _gitName.Text = "origin";
        _svnUrl.Text = _gitUrl.Text = "";
        ClearTarget();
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
        _history.Visible = repo.Candidates.Count > 0;
        _location.Text = repo.Directory;
        _location.ReadOnly = true;
        _browse.Enabled = false;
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
        line.Remove.Click += (_, _) =>
        {
            _lines.Remove(line);
            _rows.Remove(line.View);
            if (line.Primary.Checked && _lines.Count > 0)
            {
                _lines[0].Primary.Checked = true;
            }
        };
        return line;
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

    private async Task RunAsync(Func<Task> action)
    {
        Content.Enabled = false;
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
            Content.Enabled = true;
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
