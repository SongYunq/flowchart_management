# 开源许可与 AI 使用声明

> 状态：有效基线（对应课程交付物 1 外部代码许可证履行说明 & 交付物 4《AI 使用声明》）。
> 依据：[老师发布的书面要求](老师发布在线流程图管理系统要求.md)（第九节、第十一节） · [系统设计文档](系统设计文档.md) · [技术选型说明](技术选型说明.md)。

---

## 1. 外部开源代码与第三方组件清单（对应 11.1）

> **合规核验结论**：第三方绘图内核完整静态源码、原始 `LICENSE`、`NOTICE`（含子组件许可证索引与 Apache-2.0 修改声明）均已随仓库 `vendor/drawio/` 完整交付；全项目未使用任何商业流程图产品（ProcessOn、Lucidchart、亿图等）的源码、CSS、私有接口或抓取数据，未使用任何破解组件。

### 1.1 已集成与使用的开源组件台账

| 组件名称 | 用途层级 | 官方来源地址 | 实际集成版本 | 许可证类型 | 本项目履行许可证义务的具体方式 |
| --- | --- | --- | --- | --- | --- |
| **draw.io (`jgraph/drawio`)** | 第三方绘图内核（前端静态 `webapp`） | https://github.com/jgraph/drawio | `v32.8.3`<br>(`9d42d1cbb3b3043971f8fbebf5b2e932db154897`) | **Apache License 2.0** | 1. 在 `vendor/drawio/` 完整保留内核源码、原始 `LICENSE`、`VERSION` 及各子目录许可证（`img/LICENSE`、`shapes/LICENSE`、`stencils/LICENSE`、`templates/LICENSE`、`js/libavoid-js/LICENSE`）；<br>2. 在 `vendor/drawio/NOTICE` 及被定制的 `webapp/js/PreConfig.js`、`PostConfig.js` 头部显式标注本项目离线裁剪修改说明（履行 Apache-2.0 第 4(b) 与 4(d) 条义务）；<br>3. 未篡改核心引擎版权头，未冒用官方商标。 |
| **ASP.NET Core & EF Core** | 服务端 Web 宿主框架与关系型 ORM | https://github.com/dotnet/aspnetcore<br>https://github.com/dotnet/efcore | Runtime `8.0.34`<br>EF Core `8.0.11` | **MIT License** | 通过官方 NuGet 标准引用，在本声明中保留 Microsoft `.NET Foundation` 版权归属与 MIT 许可声明。 |
| **Npgsql.EntityFrameworkCore.PostgreSQL** | PostgreSQL `.NET` 驱动与 EF Core 提供程序 | https://github.com/npgsql/efcore.pg<br>https://github.com/npgsql/npgsql | `8.0.11` / `8.0.6` | **PostgreSQL License** | 宽松开源许可，通过 NuGet 标准引用并保留 Npgsql 团队版权与许可声明。 |
| **PostgreSQL** | 关系型数据库服务端 | https://www.postgresql.org/ | `16.16` | **PostgreSQL License** | 作为独立数据库服务进程运行，遵守 PostgreSQL 开源许可证。 |

### 1.2 许可证交付核验清单

- [x] `vendor/drawio/LICENSE`（Apache License 2.0 原文）已随仓库提交且完整非空
- [x] `vendor/drawio/NOTICE`（版权声明、子许可证清单与 Apache-2.0 第 4(b) 条修改说明）已随仓库提交且完整非空
- [x] `vendor/drawio/VERSION` 已锁定精确发行版本号 `32.8.3`（对应官方 Tag `v32.8.3`）
- [x] `vendor/drawio/webapp/js/PreConfig.js` 与 `PostConfig.js` 顶部均已保留原版权头并注明本项目离线裁剪修改点

---

## 2. AI 使用声明（对应 11.2）

本项目遵循课程「允许并鼓励使用 AI，公开透明声明参与范围，人工主导架构取舍并对全部提交代码负责」的纪律要求，如实记录 AI 辅助范围与人工判断介入之处。

### 2.1 各模块 AI 参与范围与人工判断介入记录

| 模块 / 阶段 | AI 参与的具体工作内容 | 人工判断、审核与工程决策介入之处 |
| --- | --- | --- |
| **1. 需求梳理与基线化**（`docs/需求分析.md`） | 辅助整理课堂补充说明与书面题目条目，辅助编排需求追踪编号（`A1–F2`、`R1–R10`、`T1–T8`、`N1–N6`、`AC-01–AC-11`）。 | 人工核对老师书面原文与课堂口径，确定双角色管理员的内容隔离红线、固定版本分享独立副本生命周期、自动封面（`P1`）与默认网格偏好（`P2`）边界。 |
| **2. 前端界面设计与样式体系**（`prototype/` 基础界面） | 辅助编写极简风格 CSS 设计令牌、SVG 图标集、原生 `<dialog>` 模态框与工作台/管理后台布局代码。 | 人工审定界面布局规范（`DS-01`–`DS-12`），严格核验禁用 `table` 页面布局、空态操作引导、表单中文即时校验及破坏性操作二次确认交互。 |
| **3. 技术架构、接口契约与数据库设计**（`docs/系统设计文档.md`、`docs/API接口文档.md`、`docs/技术选型说明.md`） | 辅助绘制四层架构图、跨层时序图、14 实体类图、双状态机及 44 个 RESTful 接口契约文档。 | 人工拍板采用 **PostgreSQL** 数据库与**直接演进现有原生 ES Modules 前端界面**的技术路线；审核确立「元数据与 5 MB XML 大字段物理分表」「三道安全校验分层落点」「分享端点 `no-store` 防缓存」等关键架构决策。 |
| **4. 后端四层实现、`draw.io` 集成与联调验证**（`src/`、`prototype/api.js`、`prototype/drawio-bridge.js`、`vendor/drawio/`） | 辅助编写手工四层 C# 代码（领域实体、应用业务服务、EF Core PostgreSQL 映射与迁移、认证授权中间件、44 个控制器端点）、`postMessage` 画布桥接层及全场景自动化验收测试脚本。 | 人工审查并把关核心边界：① 核查服务端零 XML 解析代码（`R10`）；② 修正停用账号在会话吊销下的 `403 ACCOUNT_DISABLED` 精确状态码优先级；③ 通过浏览器实测截图对比，将只读嵌入参数由 `chromeless=1` 校准为 `draw.io v32.8.3` 原生 `chrome=0` 纯净无工具栏只读模式，并将编辑态定为 `ui=kennedy` 彻底消除残留子菜单；④ 复核 5 MB 样本逐字节 SHA-256 一致性与 `vendor/drawio/` 许可证完整性。 |

### 2.2 答辩可解释性说明

仓库内所有分层边界、数据库表约束、并发锁、三道权限防线与 `draw.io` `postMessage` 通信代码均经过完整联调与人工审查，可在演示答辩时逐段说明设计意图与取舍依据。
