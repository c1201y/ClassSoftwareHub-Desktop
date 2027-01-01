# ClassSoftwareHub 开发文档

**[第一次参与开发，从这里开始](START_HERE.md)**。先跑本地检查，再跟着抽号示例找入口、验证修改。已有任务时按下面的问题直接查阅。

| 要解决的问题 | 应该读哪一份 |
|---|---|
| 哪些行为必须保留？ | [开发约定](../AGENTS.md) |
| 这个功能涉及哪些文件？ | [模块索引](MODULE_INDEX.md) |
| 规则放在哪一层，另一个入口在哪里？ | [架构与跨模块维护](ARCHITECTURE.md) |
| 改完还需要测什么？ | [变更影响清单](CHANGE_IMPACT.md) |
| 新增页面、工具、服务或设置怎么写？ | [代码模板](../templates/README.md) |
| 修改网络请求或跨端协议要注意什么？ | [共享层](../Shared/README.md) · [服务接入](防滥用接入指南.md) · [教室喊话](教室喊话-服务端接口.md) |
| 怎么验证安装包和准备发布？ | [构建与恢复](../BUILDING.md) · [更新说明模板](更新文档模板.md) |

## 数据来源

| 内容 | 客户端从哪里读 | 修改前先核对 |
|---|---|---|
| 开发文档 | 当前仓库的 docs，供开发者查阅 | 此目录不会出现在应用文档库中 |
| 软件清单 | [ShellConfig](../Core/ShellConfig.cs) 中的 SiteRepo 配置，指向 c1201y/ClassSoftwareHub | [内容同步](../Shared/Net/GithubContentSync.cs) 与本地缓存 |
| 首页公告 | [NoticeFeed](../Shared/Net/NoticeFeed.cs) 指向本仓库的[公告目录](../公告) | 文件名、版本范围和到期时间 |
| 应用内文章 | ShellConfig 的 DocsRepo 配置指向 Tiny-Nick/ClassSoftwareHub-Docs 的 main 分支，另有 [CNEL 来源](../Services/Docs/CnelDocs.cs) | [DocLibrary](../Services/Docs/DocLibrary.cs) 按“文档库/文章编号/meta.json”读取仓库文章 |

本仓库保留[文章投稿流程](../.github/workflows/doc-submission.yml)和[文章校验流程](../.github/workflows/validate-docs.yml)。它们操作本地“文档库”路径，和客户端的远端读取配置分开。改投稿链路时要用测试文章验证从生成、同步到阅读的全过程。
