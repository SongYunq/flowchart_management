# 在线流程图管理系统

.NET 平台技术课程期末作业选题二，面向个人用户。个人工作台用于创建、编辑、组织、版本回滚和受控分享流程图，管理员后台用于管理账号、角色、权限矩阵、全站图文档元数据与操作审计日志。绘图内核集成自托管离线版 `draw.io`（`v32.8.3`）。

## 项目文档

所有项目文档按 [文档目录与管理规范](docs/README.md) 以软件工程生命周期顺序编号维护：

- [01-需求分析文档](docs/01-需求分析文档.md)：开发、测试和验收的唯一需求基线（`A1–F2`、`P1–P2`、`R1–R10`、`T1–T8`、`N1–N6`）。
- [02-系统设计文档](docs/02-系统设计文档.md)：四层架构、跨层数据流、类图、双状态机、PostgreSQL 数据库设计、三道授权校验位置、draw.io 离线嵌入协议与界面设计规范清单。
- [03-API 接口文档](docs/03-API接口文档.md)：7 大模块 44 个 RESTful 接口契约、DTO 结构与中文错误码规范。
- [04-技术选型说明](docs/04-技术选型说明.md)：技术栈与 draw.io 集成方案对比、实测版本验证结果、已知局限及启动指引。
- [05-系统测试与验收清单](docs/05-系统测试与验收清单.md)：全流程功能走查、双窗口并发冲突与权限边界实操测试清单。
- [06-开源许可与 AI 使用声明](docs/06-开源许可与AI使用声明.md)：外部开源代码许可证履行台账与 AI 辅助开发透明声明。
- [07-课程题目与评分要求](docs/07-课程题目与评分要求.md)：课程原始书面题目要求、交付范围与评分标准（只读依据）。

## 技术架构基线

- **服务端**：C# / ASP.NET Core 8.0（手工四层架构：`Domain` / `Application` / `Infrastructure` / `Api`，单进程同源托管 REST API、前端工作台与离线绘图内核）
- **数据库**：PostgreSQL 16+（EF Core `Npgsql`，元数据主表与 5 MB 原始 XML `TEXT` TOAST 大字段表物理分离）
- **前端界面**：原生 HTML5 + CSS3 + ES Modules 单页工作台（`prototype/`）
- **绘图内核**：自托管开源 `draw.io v32.8.3`（`vendor/drawio/`，同源 `iframe` + `window.postMessage` 离线通信，随仓库完整保留源码、`LICENSE` 与 `NOTICE`）

## 本地运行与验收启动

1. 确保本地或局域网 PostgreSQL 16+ 已启动并创建数据库 `flowchart_db`，按需在 `src/FlowchartSystem.Api/appsettings.json`（或环境变量 `ConnectionStrings__DefaultConnection`）配置连接字符串（默认 `Host=127.0.0.1;Port=5432;Database=flowchart_db;Username=postgres;Password=postgres`）。
2. 在仓库根目录启动服务端宿主（首次启动将自动执行 EF Core 迁移并幂等初始化内置角色、权限矩阵与预置账号）：

```sh
dotnet run --project src/FlowchartSystem.Api --urls "http://0.0.0.0:5080"
```

3. 浏览器访问 [http://127.0.0.1:5080/](http://127.0.0.1:5080/)（内网断网环境下其他设备可通过服务器局域网 IP 访问）。

### 预置验收测试账号

| 登录账号 | 姓名 | 初始密码 | 内置角色 | 用途说明 |
| --- | --- | --- | --- | --- |
| `admin` | 系统管理员 | `Admin1234!` | `User` + `Admin` | 管理后台（用户、权限矩阵、全站元数据、操作日志）及本人图操作；严禁读取他人图内容 |
| `lin` | 林晓 | `User1234!` | `User` | 普通注册用户（预置示例流程图所有者） |
| `chen` | 陈屿 | `User1234!` | `User` | 普通注册用户（预置为示例图的「可编辑」协作者） |
| `zhou` | 周宁 | `User1234!` | `User` | 普通注册用户（预置为示例图的「仅查看」协作者） |

## 分支与开发流程

| 本地分支 | 跟踪的远程分支 | 用途 |
| --- | --- | --- |
| `main` | `origin/master` | 用 `git pull --ff-only` 与远程默认分支同步 |
| `dev` | `origin/develop` | 日常开发和提交 |

1. 在本地 `dev` 开发并提交，推送到远程 `develop`。当前工作区可直接执行 `git push`。
2. 在 GitHub 建立从 `develop` 到 `master` 的 PR，确认后合并。
3. 切换到本地 `main`，执行 `git pull --ff-only` 同步，再回到 `dev` 继续开发。
