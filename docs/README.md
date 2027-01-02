# ClassSoftwareHub 开发文档

**[第一次参与开发，从这里开始](START_HERE.md)**。先跑本地检查，再跟着抽号示例找入口、验证修改。已有任务时按下面的问题直接查阅。

<table class="mica-table"><tbody><tr><th>要解决的问题</th><th>应该读哪一份</th></tr><tr><td>哪些行为必须保留？</td><td>开发约定</td></tr><tr><td>这个功能涉及哪些文件？</td><td>模块索引</td></tr><tr><td>规则放在哪一层，另一个入口在哪里？</td><td>架构与跨模块维护</td></tr><tr><td>改完还需要测什么？</td><td>变更影响清单</td></tr><tr><td>新增页面、工具、服务或设置怎么写？</td><td>代码模板</td></tr><tr><td>修改网络请求或跨端协议要注意什么？</td><td>共享层 · 服务接入 · 教室喊话</td></tr><tr><td>怎么验证安装包和准备发布？</td><td>构建与恢复 · 更新说明模板</td></tr></tbody></table>

## 专项规则

- [UI、交互与文案硬规则](UI_GUIDE.md)：原生控件、卡片、母版、主题和已确认例外。
- [版本与发版规范](发版与版本规范.md)：版本一致性、不可变资产、构建来源、双包与回滚。
- [开发检查、技术债冻结与回归界线](DEVELOPMENT_GUARDS.md)：增量基线、人工观察指标和禁止顺手重写的区域。
- [2027-01-02 旧版规则复核](开发规范复核记录-2027-01-02.md)：保留、修订、废止与待验证的理由；AGENTS.OLD.md 仅为历史参考。

## 数据来源

<table class="mica-table"><tbody><tr><th>内容</th><th>客户端从哪里读</th><th>修改前先核对</th></tr><tr><td>开发文档</td><td>当前仓库的 docs，供开发者查阅</td><td>此目录不会出现在应用文档库中</td></tr><tr><td>软件清单</td><td>ShellConfig 中的 SiteRepo 配置，指向 c1201y/ClassSoftwareHub</td><td>内容同步 与本地缓存</td></tr><tr><td>首页公告</td><td>NoticeFeed 指向本仓库的公告目录</td><td>文件名、版本范围和到期时间</td></tr><tr><td>应用内文章</td><td>ShellConfig 的 DocsRepo 配置指向 Tiny-Nick/ClassSoftwareHub-Docs 的 main 分支，另有 CNEL 来源</td><td>DocLibrary 按“文档库/文章编号/meta.json”读取仓库文章</td></tr></tbody></table>

本仓库保留[文章投稿流程](../.github/workflows/doc-submission.yml)和[文章校验流程](../.github/workflows/validate-docs.yml)。它们操作本地“文档库”路径，和客户端的远端读取配置分开。改投稿链路时要用测试文章验证从生成、同步到阅读的全过程。
