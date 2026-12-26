# 参与贡献指南（Contributing）

感谢你关注并愿意参与 **AzurPromilia-AutoPilot (APAP NEXT)** 的开发！在提交 Issue 或 Pull Request 之前，请先阅读以下分支与协作约定。

## 分支说明

- **NEXT-main**：默认主线与正式发布分支，仅用于发版与维护者合入。**请勿直接向 NEXT-main 提交功能或修复 PR。**
- **NEXT-dev**：日常开发与集成测试分支，**所有新功能、Bug 修复与文档改进 PR 请统一提交到 NEXT-dev**。
- **past/***：旧版经典 APAP（Python 版）历史归档分支，已停止维护。

## 提交 Pull Request 流程

1. Fork 本仓库，并从 **NEXT-dev** 拉取新的开发分支（例如 eat/xxx 或 ix/xxx）。
2. 参考仓库根目录的开发指南与 docs/ 下的架构及模块规范完成修改，尽量保持单次 PR 聚焦单一主题。
3. 提交 PR 前请先在本地完成基础自检：
   - 后端 .NET 解决方案可正常编译并通过相关单元测试；
   - 若修改了前端界面或文案，已执行前端构建并确认无报错；
   - 未误提交个人配置文件、运行时缓存、本地路线数据或私密信息。
4. 在 GitHub 发起 PR 时，**务必将目标分支（base branch）改为 NEXT-dev**，并按 PR 模板填写改动说明与验证方式。

## 提交 Issue 规范

- 提交前请先确认使用的是 [Releases](https://github.com/xeKapw/AzurPromilia-AutoPilot/releases) 中的最新 **APAP NEXT** 版本，并搜索是否已有相同 Issue。
- 反馈 Bug 时请使用 Bug 反馈模板，完整提供版本号、运行模式（本机 / 子会话 / 云游戏）、区服、所在地图及复现步骤或截图日志。

## 开源许可

本仓库源代码遵循 [GNU Affero General Public License v3.0 (AGPL-3.0)](LICENSE) 协议，向本仓库提交贡献即表示你同意所提交代码在同一协议下发布。