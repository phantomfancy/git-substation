# git-substation

## 介绍

GitSubstation 是一个跨平台的 git-svn 仓库配置工具。

如果你现在正在一个SVN仓库上工作，你可能会发现，在svn上进行提交和合并，完全是一场灾难。

> `Merging in subversion is a complete disaster.`——Linus Torvalds

相比svn，git具有去中心化、方便的暂存区，廉价的分支的诸多优势，在日常开发中显著更方便。git官方提供了`git-svn`工具，可以使用git管理svn仓库中的代码库，并在两种版本控制系统之间进行无缝转换。

但是，要将分散在不同目录下的 SVN 分支导入同一个 Git 仓库，往往需要手动配置分支映射。即使已有 Git 镜像，通过 `git clone` 克隆后也需要重新配置 git-svn，非常麻烦。GitSubstation旨在自动生成脚本并执行，以此简化这些git,svn有关的繁琐操作。

```mermaid
flowchart TD
    SVN[(SVN 仓库)]
    Git[(Git 远端仓库)]
    Local[(已有本地仓库)]

    subgraph GSS[GitSubstation]
        direction TB
        QuerySVN[查询 SVN 分支]
        QueryGit[查询 Git 分支]
        History[读取配置与提交历史]

        Mapping["分支映射<br/>trunk ↔ main ↔ origin/main<br/>branches/dev ↔ dev ↔ origin/dev"]
        Config[生成 Git 与 git-svn 配置命令]

        QuerySVN --> Mapping
        QueryGit --> Mapping
        History --> Mapping
        Mapping --> Config
    end

    SVN --> QuerySVN
    Git --> QueryGit
    Local --> History

    Config --> Execute[直接执行]
    Config --> Export[导出脚本]

    Execute --> Repo[(本地 Git 仓库)]
    Export --> Script[PowerShell / Batch / Shell]
```

GitSubstation 允许直接指定SVN分支、Git分支和Git远端分支之间的对应关系来创建Git仓库，也可以在已有的提交历史的Git仓库恢复SVN关联。

## 支持

要求：

- [Git](https://git-scm.com/)
- [Subversion](https://subversion.apache.org/)
- [git-svn](https://git-scm.com/docs/git-svn)，windows平台使用git for windows 2.53及之前版本，或者使用MSYS2 git，原因：<https://github.com/git-for-windows/git/issues/5405>

平台：

| 平台 | x64 | ARM64 |
|---|:---:|:---:|
| Windows | ✓ | ✓ |
| Linux | ✓ | ✓ |
| macOS | ✓ | ✓ |

客户端：提供CLI `gssn` 和Avalonia和Eto两个GUI。

语言：简体中文，英文

## 功能

- **创建仓库**
  - 从 SVN 仓库导入指定分支。
  - 从已有的 Git 镜像创建 git-svn 仓库。
  - 自定义本地分支名、远端名及 SVN 跟踪引用。
- **管理分支**
  - 查询 SVN 分支及其最后修改的版本号。
  - 查询 Git 远端分支。
  - 添加、修改和解除分支关联。
  - 在同一个仓库中管理多个 SVN 和 Git 远端。
- **恢复配置**
  - 从 Git 提交历史中识别 SVN 分支。
  - 根据 git-svn-id 恢复 SVN 关联。
- **导出脚本**
  - 预览并导出仓库配置命令。
  - 根据已有仓库的配置生成重建脚本。
  - 支持 PowerShell、Batch 和 Shell。
