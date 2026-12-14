```mermaid
flowchart TD
    Start[/用户输入：新建仓库、打开已有仓库或配置工具/]
    subgraph New [新建仓库]
        Source[/用户输入：选择 SVN 或 Git 远端/]
        S[/用户输入：SVN 项目地址/]
        G[/用户输入：Git 远端地址/]
        SvnBranches[查询 SVN 分支]
        Refs[列出 Git 远端分支]
        SelectSvn[/用户输入：勾选 SVN 分支/]
        Remotes[/用户输入：勾选远端分支/]
        Local[/用户输入：本地保存位置和仓库名/]
    end
    subgraph Existing [已有仓库]
        Open[/用户输入：选择本地仓库目录/]
        ReadGit[读取本地分支和 Git 上游]
        ReadSvn[读取 SVN 远端和跟踪引用]
        Match[从历史中找出候选 SVN 分支]
    end
    subgraph Settings [工具配置]
        SettingsMenu[/用户输入：选择设置项/]
        Detect[自动查找 Git、SVN、git-svn]
        ToolPath[/用户输入：沿用或指定路径/]
        Check[显示工具路径和版本]
        Pref[/用户输入：其他偏好/]
        Spare[预留]
        Save([保存设置])
    end
    subgraph Branches [分支对应关系]
        Table[自动填入已知的 Local · SVN · Git 对应关系]
        L[/用户输入：新增或选中一行，指定本地分支名/]
        SvnRemote[/用户输入：SVN 远端名与地址/]
        GitRemote[/用户输入：Git 远端名与地址/]
        SvnRef[/用户输入：SVN 分支和跟踪引用名/]
        GitRef[/用户输入：选择 Git 远端分支/]
        Unlink[/用户输入：要解除的 SVN 或 Git 关联/]
        Rebuild[/用户输入：选择仓库和分支/]
        Ready[/用户输入：沿用或选择默认分支/]
    end
    subgraph Run [直接执行]
        Execute[使用本机工具执行配置命令]
        Result([显示执行结果])
    end
    subgraph Export [导出脚本]
        Options[/用户输入：脚本格式和工具路径/]
        Preview[显示脚本]
        Destination[/用户输入：文件名和保存位置/]
    end
    Start --> Source
    Source --> S
    Source --> G
    S --> SvnBranches
    G --> Refs
    SvnBranches --> SelectSvn
    Refs --> Remotes
    SelectSvn --> Local
    Remotes --> Local
    Start --> Open
    Open --> ReadGit
    ReadGit --> ReadSvn
    ReadSvn --> Match
    Start --> SettingsMenu
    SettingsMenu --> Detect
    SettingsMenu --> Pref
    SettingsMenu -.-> Spare
    Detect --> ToolPath
    ToolPath --> Check
    Check --> Save
    Pref --> Save
    Local --> Table
    Match --> Table
    Table --> |新增或修改| L
    L --> |配置 SVN| SvnRemote
    L --> |配置 Git| GitRemote
    SvnRemote --> SvnRef
    GitRemote --> GitRef
    Table --> |解除关联| Unlink
    Table --> |按现有配置重建| Rebuild
    SvnRef --> Ready
    GitRef --> Ready
    Unlink --> Ready
    Ready --> |用户输入：继续编辑| Table
    Table --> |用户输入：沿用现有映射| Ready
    Ready --> |用户输入：直接执行| Execute
    Execute --> Result
    Ready --> |用户输入：导出脚本| Options
    Rebuild --> Options
    Options --> Preview
    Preview --> Destination
    classDef opNode fill:#ffffff,stroke:#94a9bd,color:#172f43
    class SvnBranches,Refs,ReadGit,ReadSvn,Match,Detect,Check,Execute,Preview opNode
    classDef endNode fill:#125d57,stroke:#125d57,color:#ffffff
    class Save,Result endNode
    classDef inputNode fill:#eaf3ff,stroke:#5486bd,color:#133d6c
    class Start,Source,S,G,SelectSvn,Remotes,Local,Open,SettingsMenu,ToolPath,Pref,L,SvnRemote,GitRemote,SvnRef,GitRef,Unlink,Rebuild,Ready,Options,Destination inputNode
    classDef hubNode fill:#d8f1eb,stroke:#278573,color:#104c47
    class Table hubNode
    classDef spareNode fill:#f7f9fc,stroke:#9eadbe,color:#60768f,stroke-dasharray:4 4
    class Spare spareNode
```
