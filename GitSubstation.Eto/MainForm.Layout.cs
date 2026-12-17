using System.Diagnostics.CodeAnalysis;
using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Desktop;

namespace GitSubstation.EtoGui;

internal sealed partial class MainForm
{
    private readonly RadioButton _fromSvn = new() { Text = "SVN", Checked = true };
    private RadioButton _fromGit;
    private TableLayout _source;
    private readonly TextBox _svnName = new() { Text = "svn", Width = 100 };
    private readonly TextBox _gitName = new() { Text = "origin", Width = 100 };
    private readonly TextBox _svnUrl = new();
    private readonly TextBox _gitUrl = new();
    private readonly TextBox _location = new();

    private Command _browseCommand;
    private Command _historyCommand;
    private Command _removeCommand;

    private readonly Label _status = new()
    {
        VerticalAlignment = VerticalAlignment.Center,
        Wrap = WrapMode.None,
        Trimming = TextTrimming.CharacterEllipsis
    };

    private readonly Scrollable _branchScroll = new() { Border = BorderType.None, ExpandContentHeight = false };
    private readonly StackLayout _rows = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };

    [MemberNotNull(nameof(_fromGit), nameof(_source), nameof(_browseCommand), nameof(_historyCommand), nameof(_removeCommand))]
    private void InitializeComponent()
    {
        ClientSize = new Size(820, 400);
        MinimumSize = new Size(720, 400);
        int gap = (int)Math.Round(8 * LogicalPixelSize);
        Padding = new Padding(gap * 2, gap + gap / 2);

        // 菜单、工具栏和表单按钮共用命令，执行中同步禁用。
        var repository = new ButtonMenuItem();
        var branches = new ButtonMenuItem();
        var tools = new ButtonMenuItem();
        var chinese = new RadioMenuItem { Text = "简体中文" };
        var english = new RadioMenuItem(chinese) { Text = "English" };
        var language = new ButtonMenuItem { Items = { chinese, english } };
        chinese.Click += (_, _) => ChangeLanguage("zh");
        english.Click += (_, _) => ChangeLanguage("en");

        var about = new ButtonMenuItem(ShowAbout);
        Menu = new MenuBar
        {
            Items = { repository, branches, tools, language },
            AboutItem = about
        };

        // macOS 将“关于”放在应用菜单中。
        var help = OperatingSystem.IsMacOS() ? null : Menu.HelpMenu;
        _language.Changed += () =>
        {
            repository.Text = Strings.RepositoryMenu;
            branches.Text = Strings.BranchMenu;
            tools.Text = Strings.ToolsMenu;
            language.Text = Strings.LanguageMenu;
            chinese.Checked = _model.Tools.Language != "en";
            english.Checked = _model.Tools.Language == "en";
            about.Text = Strings.AboutTitle;
            if (help != null)
            {
                help.Text = Strings.HelpMenu;
            }
        };

        ToolBar = new ToolBar { TextAlign = ToolBarTextAlign.Right };

        AddCommand(repository, "New", (_, _) => _model.NewRepository(),
            () => Strings.NewRepository, () => Strings.New);
        AddCommand(repository, "Open", OpenRepository,
            () => Strings.OpenRepository, () => Strings.Open);
        _browseCommand = AddCommand(repository, "Browse", BrowseLocalFolder,
            () => Strings.SelectFolder, () => Strings.Folder);

        ToolBar.Items.Add(new SeparatorToolItem());
        var findSvn = AddCommand(branches, "Svn", async (_, _) => await _model.PickSvnBranchesAsync(ShowPickerAsync),
            () => Strings.FindSvn, () => Strings.SvnBranches);
        var selectGit = AddCommand(branches, "Git", async (_, _) => await _model.PickGitBranchesAsync(ShowPickerAsync),
            () => Strings.SelectGit, () => Strings.GitBranches);
        _historyCommand = AddCommand(branches, "History", (_, _) => _model.FillHistory(),
            () => Strings.FillHistory, () => Strings.History);

        branches.Items.Add(new SeparatorMenuItem());
        ToolBar.Items.Add(new SeparatorToolItem());
        var addBranch = AddCommand(branches, "Add", AddBranch,
            () => Strings.AddBranch, () => Strings.Add);
        _removeCommand = AddCommand(branches, "Remove", ChooseLineToRemove,
            () => Strings.RemoveMapping, () => Strings.Remove);

        ToolBar.Items.Add(new SeparatorToolItem());
        var export = AddCommand(tools, "Export", ExportScript,
            () => Strings.ExportMenu, () => Strings.Export);
        var run = AddCommand(tools, "Run", async (_, _) => await _model.ConfigureAsync(),
            () => Strings.RunMenu, () => Strings.Run);

        tools.Items.Add(new SeparatorMenuItem());
        ToolBar.Items.Add(new SeparatorToolItem());
        AddCommand(tools, "Settings", ShowSettings,
            () => Strings.SettingsMenu, () => Strings.Settings);

        // 仓库来源和远端地址。
        _fromGit = _language.BindText(new RadioButton(_fromSvn), () => Strings.GitRemote);
        _fromGit.CheckedChanged += (_, _) => _model.FromGit = _fromGit.Checked;
        _source = TableLayout.Horizontal(gap, LabelFor(() => Strings.Source), _fromSvn, _fromGit, null);

        var remotes = new TableLayout
        {
            Spacing = new Size(gap, gap),
            Rows =
            {
                new TableRow(LabelFor(() => "SVN"), _svnName, new TableCell(_svnUrl, true),
                    ButtonFor(findSvn, () => Strings.Find)),
                new TableRow(LabelFor(() => "Git"), _gitName, _gitUrl,
                    ButtonFor(selectGit, () => Strings.Select))
            }
        };
        var local = TableLayout.Horizontal(gap, LabelFor(() => Strings.Local), new TableCell(_location, true),
            ButtonFor(_browseCommand, () => Strings.Browse));

        // 分支映射。
        var title = new Label { VerticalAlignment = VerticalAlignment.Center, Font = SystemFonts.Default() };
        var addButton = ButtonFor(addBranch, () => Strings.AddBranchButton);
        addButton.Font = SystemFonts.Default();
        _language.BindText(title, () => Strings.BranchMappings);

        _rows.Spacing = gap;
        _branchScroll.Content = _rows;
        var header = BranchLine.Header(gap, _language);

        // 滚动条出现后，表头仍需与输入列对齐。
        _rows.SizeChanged += (_, _) =>
        {
            int gutter = Math.Max(0, _branchScroll.Width - _rows.Width);
            header.Padding = new Padding(0, 0, (int)Math.Round(gutter * LogicalPixelSize), 0);
        };

        var mappings = new GroupBox
        {
            Padding = new Padding(gap, 0, gap, gap),
            Content = new StackLayout
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Spacing = gap / 2,
                Items =
                {
                    TableLayout.Horizontal(gap, title, addButton, null),
                    header,
                    new StackLayoutItem(_branchScroll, true)
                }
            }
        };

        var actions = TableLayout.Horizontal(gap, new TableCell(_status, true),
            ButtonFor(export, () => Strings.ExportButton), ButtonFor(run, () => Strings.RunButton));

        Content = new StackLayout
        {
            Spacing = gap,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Items =
            {
                _source,
                remotes,
                local,
                new StackLayoutItem(mappings, true),
                actions
            }
        };
    }

    private Command AddCommand(ButtonMenuItem menu, string icon, EventHandler<EventArgs> execute,
        Func<string> menuText, Func<string> toolbarText)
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
            item.Text = menuText();
            button.ToolTip = item.Text;
            button.Text = toolbarText();
        };
        return command;
    }

    private Button ButtonFor(Command command, Func<string> text)
    {
        return _language.BindText(new Button { Command = command }, text);
    }

    private Label LabelFor(Func<string> text)
    {
        var label = new Label { Width = 48, VerticalAlignment = VerticalAlignment.Center };
        return _language.BindText(label, text);
    }
}
