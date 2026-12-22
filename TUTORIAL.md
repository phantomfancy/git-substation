# tutorial

假设有如下 SVN 项目。

```text
https://svn.example.com/repos/Project
├── trunk
├── branches
│   ├── develop
│   ├── release
│   └── experimental
└── tags
```

## 使用 GUI

若要将 `trunk`、`branches/develop` 和 `branches/release` 导入同一个 Git 仓库：

1. 点击「新建仓库」，填写 SVN 项目地址。
2. 点击「查询 SVN 分支」，勾选需要导入的分支。
3. 指定本地仓库的保存位置。
4. 确认分支映射及默认分支。
5. 点击「直接执行」。

对应的分支映射如下。

| 本地分支 | SVN 分支 | SVN 跟踪引用 |
|---|---|---|
| main | trunk | svn/trunk |
| develop | branches/develop | svn/develop |
| release | branches/release | svn/release |

可以选择「导出脚本」，保存并自行执行生成的脚本。

## 使用 CLI

### 检查外部工具

```shell
gssn tools
```

### 查看帮助

```shell
gssn --help
```

### 从 SVN 创建仓库

查询 SVN 分支：

```shell
gssn list-svn https://svn.example.com/repos/Project
```

导入指定分支：

```shell
gssn new Project --svn https://svn.example.com/repos/Project \
    --branch main trunk = - \
    --branch develop branches/develop = - \
    --branch release branches/release = -
```

### 从 Git 镜像创建仓库

```shell
gssn new Project --from-git --git https://github.com/example/Project.git \
    --svn https://svn.example.com/repos/Project \
    --branch main trunk = = \
    --branch develop branches/develop = = \
    --branch release branches/release = =
```

### 查看已有仓库的配置

```shell
gssn show Project
```

### 从提交历史恢复 SVN 关联

```shell
git clone https://github.com/example/Project.git
gssn edit Project --svn https://svn.example.com/repos/Project --from-history
```

### 导出仓库重建脚本

```shell
gssn rebuild Project --to Project-New --export setup.ps1 --portable
```

更多命令及参数请参阅帮助。
