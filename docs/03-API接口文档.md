# 在线流程图管理系统 API 接口文档

> 状态：前后端联调与 ASP.NET Core 服务端实现的有效设计基线。
> 依据：[01-需求分析文档](01-需求分析文档.md)（功能 `A1–F2`、`P1–P2`，规则 `R1–R10`，技术约束 `T1–T8`，质量判据 `N1–N6`） · [02-系统设计文档](02-系统设计文档.md) · [07-课程题目与评分要求](07-课程题目与评分要求.md) · 前端界面工程（`prototype/`）。

---

## 目录

1. [接口设计总则与命名规范](#1-接口设计总则与命名规范)
2. [认证与三道授权校验规范（T5–T7）](#2-认证与三道授权校验规范t5t7)
3. [接口总览与需求追踪矩阵](#3-接口总览与需求追踪矩阵)
4. [认证与个人账号模块（Auth & Users）](#4-认证与个人账号模块auth--users)
5. [个人文件夹模块（Folders）](#5-个人文件夹模块folders)
6. [图文档核心模块（Diagrams）](#6-图文档核心模块diagrams)
7. [历史版本与回滚模块（Versions）](#7-历史版本与回滚模块versions)
8. [回收站模块（Recycle Bin）](#8-回收站模块recycle-bin)
9. [分享、协作与所有权模块（Sharing & Collaboration）](#9-分享协作与所有权模块sharing--collaboration)
10. [系统管理后台模块（Administration）](#10-系统管理后台模块administration)
11. [核心数据结构字典（DTO Schemas）](#11-核心数据结构字典dto-schemas)

---

## 1. 接口设计总则与命名规范

### 1.1 基础路径与协议约定

- **基础前缀**：`/api/v1`
- **字符编码**：全链路强制使用 `UTF-8`。
- **请求/响应类型**：常规接口使用 `application/json`；`.drawio` 文件导入使用 `multipart/form-data`；`.drawio` 源文件导出返回 `application/xml; charset=utf-8` 附件流。
- **敏感与大字段传输红线（课堂约束 & N2）**：图的原始 `xml` 内容只允许置于 HTTP 请求体或响应体中传输，**严禁出现在任何 URL 查询参数或路径参数中**。

### 1.2 RESTful URI 命名规范

1. **资源名词复数化**：集合资源统一采用小写英文复数名词，多词组合使用连字符（`kebab-case`），如 `/users`、`/folders`、`/diagrams`、`/share-links`、`/recycle-bin`、`/audit-logs`。
2. **禁止动词式杂乱路径**：常规增删改查通过标准 HTTP 方法表达，禁止出现 `/getDiagramList`、`/doSave`、`/deleteFolderById`、`/updateUserRoleInfo` 等非规范命名。
3. **受控的状态转换子路径**：仅针对无法直接映射为简单属性覆写的复合业务动作，在资源实例下使用业界通用的简短动词名词化子路径：
   - 认证动作：`POST /auth/login`、`POST /auth/logout`
   - 图文档动作：`POST /diagrams/import`、`GET /diagrams/{diagramId}/export`、`POST /diagrams/{diagramId}/copy`、`POST /diagrams/{diagramId}/transfer`
   - 版本与回收动作：`POST /diagrams/{diagramId}/versions/{versionNumber}/rollback`、`POST /recycle-bin/diagrams/{diagramId}/restore`
4. **管理端与用户端路由物理隔离**：全站后台管理接口统一归口至 `/api/v1/admin/*` 命名空间下，与个人工作台业务路由完全分离，便于在端点层实施严格的权限点隔离（`T6`）与图形内容物理隔离（`N1`）。
5. **路径参数命名**：统一采用语义明确的 `camelCase` 占位符，如 `{diagramId}`、`{folderId}`、`{versionNumber}`、`{linkId}`、`{token}`、`{userId}`、`{roleCode}`。

### 1.3 HTTP 方法语义

| HTTP 方法 | 语义约定 | 典型场景 |
| --- | --- | --- |
| `GET` | 读取单个资源或分页集合，不改变业务状态（匿名分享读取按 `E5` 累加访问计数除外） | 获取图列表、读取图详情、查询操作日志 |
| `POST` | 创建新资源，或触发原子性业务状态转换动作 | 新建流程图、导入文件、创建分享链接、回滚版本、还原图、转交所有权 |
| `PUT` | 完整替换子资源值或集合（天然幂等或带版本条件更新） | 保存图画布内容（`.../content`）、设置图所属文件夹（`.../folder`）、修改密码、分配角色集合、更新角色权限集合 |
| `PATCH` | 局部更新资源的部分元数据字段或启停状态 | 重命名图或文件夹、更新个人绘图偏好、调整协作者权限、启停用户账号 |
| `DELETE` | 删除资源（活跃图软删除移入回收站、回收站图彻底删除、撤销分享链接、移除协作者） | 移入回收站、彻底删除、删除文件夹、撤销链接 |

### 1.4 字段格式与通用分页约定

- **JSON 属性命名**：统一使用 `camelCase`（对应 ASP.NET Core `JsonSerializerDefaults.Web` 默认策略）。
- **主键与标识符**：业务实体 ID（用户、文件夹、图文档、分享链接管理 ID、操作日志）统一使用 `UUID`（C# `Guid` 字符串，如 `"3fa85f64-5717-4562-b3fc-2c963f66afa6"`）；内置角色标识使用固定编码 `"Guest"`、`"User"`、`"Admin"`；分享访问凭证使用至少 32 位高熵 URL 安全随机令牌 `token`。
- **时间格式**：接口传输统一采用 ISO 8601 标准格式（UTC 或带时区偏移，如 `"2026-12-13T02:08:08Z"`）；前端展示层按 `Asia/Shanghai` 时区统一格式化为 `yyyy-MM-dd HH:mm`，空值显示 `—`。日期范围筛选参数统一采用 `YYYY-MM-DD`（闭区间，含起止当日全天）。
- **请求体体积上限（T4 & N4）**：图内容保存与 `.drawio` 文件导入接口须支持单图最大 **5 MB**（`5,242,880` 字节）的原始 XML，ASP.NET Core 对应端点须配置请求体大小限制不低于 6 MB（预留 JSON 封装与缩略图开销）。
- **通用分页参数（Query）**：
  - `page`：页码，从 `1` 开始的整数，默认 `1`。
  - `pageSize`：每页条数，取值范围 `1–100`，工作台卡片网格与常规管理表格默认 `8`（管理后台「操作日志」页前端默认传 `15`）。
- **通用分页响应结构**：
  ```json
  {
    "items": [],
    "total": 42,
    "page": 1,
    "pageSize": 8,
    "totalPages": 6
  }
  ```

### 1.5 HTTP 状态码与统一错误响应（UI2 / 8.2.3）

成功请求直接返回业务 DTO：
- `200 OK`：查询、更新、状态转换成功并返回响应体。
- `201 Created`：创建资源成功并返回新资源表示（建议同时携带 `Location` 响应头）。
- `204 No Content`：登出、删除、撤销等操作成功且无需返回正文。

失败请求使用标准 HTTP 4xx/5xx 状态码，并返回统一 JSON 错误结构。**所有 `message` 字段必须为面向终端用户的简体中文提示，严禁暴露数据库连接串、内部表名、端口号、异常堆栈或未翻译的英文框架报错（验收条款 8.2.3 / UI2）：**

```json
{
  "code": "VALIDATION_ERROR",
  "message": "请求参数未通过校验，请检查输入内容。",
  "errors": {
    "username": ["登录账号须为 3 至 24 位英文字母、数字或下划线。"]
  },
  "details": null,
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-00"
}
```

#### 标准状态码与业务错误码对照表

| HTTP 状态码 | 业务错误码 `code` | 触发场景与前端处理约定 |
| --- | --- | --- |
| `400 Bad Request` | `VALIDATION_ERROR` | 必填项缺失、长度越界、日期区间反转（结束早于开始）、确认口令不匹配、文件非 UTF-8 或非 `.drawio` 后缀 |
| `400 Bad Request` | `DIAGRAM_NOT_SAVED` | 流程图尚未保存过任何版本（`currentVersion == 0`），尝试导出或创建分享链接 |
| `400 Bad Request` | `SELF_OPERATION_FORBIDDEN` | 管理员尝试停用当前本人账号、移除本人 `Admin` 角色，或用户尝试添加本人为协作者/转交给本人 |
| `401 Unauthorized` | `UNAUTHORIZED` | 未携带访问令牌、令牌签名无效、令牌已过期，或令牌已因登出/改密/重置密码而注销（前端跳转登录页） |
| `401 Unauthorized` | `INVALID_CREDENTIALS` | 登录时账号或密码错误，或修改密码时当前密码错误 |
| `403 Forbidden` | `ACCOUNT_DISABLED` | 账号已被管理员停用，拒绝登录或拒绝现有请求 |
| `403 Forbidden` | `PERMISSION_DENIED` | **第一层校验未通过（T6-L1）**：当前账号角色未持有或已被关闭所需权限点（含 `Guest` 被关闭 `diagram.view_shared`） |
| `403 Forbidden` | `RESOURCE_ACCESS_DENIED` | **第二层校验未通过（T6-L2）**：账号对目标流程图或文件夹无归属权/所需协作权，或管理员尝试访问他人图形内容（`N1`） |
| `404 Not Found` | `RESOURCE_NOT_FOUND` | 目标流程图、文件夹、历史版本（含已被 20 版策略淘汰的版本）、用户、协作者或分享链接不存在，或图当前处于回收站而从常规入口访问 |
| `404 Not Found` | `SHARE_LINK_INVALID` | **匿名令牌校验未通过（T7）**：分享令牌不存在、已过期、已被撤销、所属图已移入回收站或已发生所有权转交（响应严禁包含任何图内容） |
| `409 Conflict` | `VERSION_CONFLICT` | **并发保存冲突（R6）**：提交的 `baseVersion` 落后于服务端 `currentVersion` 且未显式确认覆盖，`details` 返回最新版本号与更新时间，前端弹出「放弃 / 覆盖」对话框 |
| `409 Conflict` | `DUPLICATE_RESOURCE` | 登录账号已存在、同一用户下文件夹重名、同一所有者名下活跃流程图重名（涵盖新建、导入、重命名、另存副本、回收站还原、转交所有权接收方重名）、目标用户已在协作者列表中 |
| `413 Payload Too Large` | `PAYLOAD_TOO_LARGE` | 提交或导入的 `.drawio` XML 超过 5 MB 上限（`T4`） |
| `422 Unprocessable Entity` | `PERMISSION_NOT_ASSIGNABLE` | 管理员尝试为角色授予权限矩阵中的留空项（`A4`），或尝试将持有 `Admin` 角色的账号添加为他人图的协作者（`R4` / 角色边界） |
| `500 Internal Server Error` | `INTERNAL_ERROR` | 服务端未预期故障，返回通用中文提示「系统处理请求时发生异常，请稍后重试。」，详细堆栈仅写入服务端日志 |

---

## 2. 认证与三道授权校验规范（T5–T7）

课程评分明确要求**端点级权限校验、资源归属校验、匿名分享令牌校验**三道防线全部实现且代码位置可指认。所有接口严格按下述机制执行：

### 2.1 身份认证与凭据即时失效（T5 / N2）

1. **认证传递方式**：除 `POST /api/v1/auth/login` 与 `GET /api/v1/shares/{token}` 两个公开端点外，其余全部端点必须在请求头携带：
   ```http
   Authorization: Bearer <accessToken>
   ```
2. **密码存储**：服务端严禁明文或无盐哈希存库，须采用带随机盐值的慢哈希算法（如 ASP.NET Core `PasswordHasher<TUser>` / PBKDF2、Argon2id 或 bcrypt）存储。
3. **凭据立即失效机制**：服务端持久化维护活跃会话记录（如 `UserSessions` 表存储令牌标识 `jti`/哈希及撤销状态，或校验用户的 `SecurityStamp` + 单令牌撤销表）。发生以下任一事件时，**原有令牌立即失效**，后续携带原令牌的请求一律返回 `401 Unauthorized`（停用返回 `403 ACCOUNT_DISABLED`）：
   - 用户调用 `POST /api/v1/auth/logout` 主动登出（仅注销当前会话令牌）；
   - 用户调用 `PUT /api/v1/users/me/password` 修改本人密码（注销该账号此前签发的全部令牌）；
   - 管理员调用 `PUT /api/v1/admin/users/{userId}/password` 重置该用户密码（注销该账号全部活跃令牌）；
   - 管理员调用 `PATCH /api/v1/admin/users/{userId}/status` 停用该用户（注销该账号全部活跃令牌并在鉴权中间件拦截 `isActive == false`）。

### 2.2 双层业务授权校验模型（T6 / R1–R5 / N1）

每一次已认证的业务请求均须依次通过两层校验，缺一不可：

- **第一层：端点级角色与权限点校验（T6-L1，建议实现于 ASP.NET Core `AuthorizationHandler` / `[RequirePermission("...")]` 特性）**
  - 读取当前登录用户的角色集合（如 `["User"]` 或 `["User", "Admin"]`），实时查询数据库/缓存中对应有效角色的**当前已开启**权限点（确保 `A4` 角色授权开关即时生效）。**双角色管理员仅按 `Admin` 列判定，严禁借用 `User` 列补足留空项或已关闭项**（`RoleCodes.ResolveEffectivePermissionRoles`）。
  - 若端点要求单一权限点（如 `diagram.create`、`admin.user_manage`），用户有效权限集必须包含该权限点。
  - 若端点允许「所有者或编辑协作者」共同调用（如保存图、历史版本、回滚、导出），端点第一层校验要求用户至少持有 `diagram.edit_own` **或** `diagram.edit_shared` 之一；否则在进入控制器方法体前直接返回 `403 PERMISSION_DENIED`。

- **第二层：方法体内资源归属与协作边界校验（T6-L2，实现于应用服务层 / 领域服务方法体内）**
  - 加载目标资源元数据（严禁解析图形 XML 判定权限，遵守 `R10`），按以下判定表核验当前用户与目标资源的关系：

| 目标操作类别 | 回收站状态要求 | 允许的资源关系与细粒度权限组合 | 管理员内容隔离红线（2.1 / N1） |
| --- | --- | --- | --- |
| 读取/打开图详情（`B2`） | `deletedAt == null` | `ownerId == currentUserId`；或非管理员账号在 `collaborators` 中具有 `view` / `edit` 权限 | 若 `currentUserId != ownerId` 且当前用户持有 `Admin` 角色，**一律拒绝（`403`）** |
| 保存内容/查看版本/预览版本/回滚/导出（`B3, D2, F1`） | `deletedAt == null` | （`ownerId == currentUserId` 且持有 `diagram.edit_own`）；或（非管理员账号为 `edit` 协作者且持有 `diagram.edit_shared`） | 同上，非本人的管理员账号一律拒绝 |
| 另存为副本（`B5`） | `deletedAt == null` | 满足上一行「可编辑」条件，**且**同时持有 `diagram.create` | 同上 |
| 重命名/移动文件夹（`B4, C2`） | `deletedAt == null` | 仅限 `ownerId == currentUserId` 且持有 `diagram.edit_own`（编辑协作者无权执行） | 仅本人拥有的图可操作 |
| 移入回收站（`B6`） | `deletedAt == null` | 仅限 `ownerId == currentUserId` 且持有 `diagram.delete_own` | 仅本人拥有的图可操作 |
| 回收站查看/还原/彻底删除（`D3`） | `deletedAt != null` 且未超 30 天 | 仅限 `ownerId == currentUserId`；还原需 `diagram.restore`（仅 `User` 列具备），彻底删除需 `diagram.delete_own` | 仅本人拥有的图可操作；管理员因 `Admin` 列无 `diagram.restore` 不可还原 |
| 管理分享链接与协作者（`E1, E3, E5`） | `deletedAt == null` | 仅限 `ownerId == currentUserId` 且持有 `diagram.share`（仅 `User` 列具备） | 管理员因 `Admin` 列无 `diagram.share` 不可管理分享或协作者 |
| 转交所有权（`E4`） | `deletedAt == null` | 仅限 `ownerId == currentUserId` 且持有 `diagram.transfer`（仅 `User` 列具备） | 管理员因 `Admin` 列无 `diagram.transfer` 不可转交所有权 |

### 2.3 匿名分享令牌校验与防缓存规范（T7 / R3 / E2 / E5）

`GET /api/v1/shares/{token}` 是全系统唯一的匿名图数据读取端点，首先须拒绝任何携带有效登录凭据的请求（返回 `403 PERMISSION_DENIED`，因 `diagram.view_shared` 仅授予未登录 `Guest`），随后服务端必须严格按序完成以下 **5 项校验**，任一项不通过即返回 `404 SHARE_LINK_INVALID`（`Guest` 权限被关返回 `403 PERMISSION_DENIED`），**失败响应体严禁携带任何图形内容，且不得增加访问计数**：

1. **角色矩阵权限校验**：内置 `Guest` 角色的 `diagram.view_shared` 权限点当前处于启用状态。
2. **令牌存在性校验**：`token` 非空且在分享链接表中精确匹配到记录。
3. **撤销状态校验**：`link.revokedAt == null`（含所有者手动撤销、移入回收站自动撤销、所有权转交自动撤销三种失效来源）。
4. **有效期校验**：`link.expiresAt == null || link.expiresAt > UtcNow`。若检测发现刚过期且该链接引用了固定版本分享副本，当其为最后一条引用该副本的链接时顺带清理副本（`R3.1`）。
5. **所属图状态校验**：关联流程图存在且 `diagram.deletedAt == null`。

全部通过后：
- 原子递增 `link.visitCount += 1`（`E5`）；
- **强制写入防缓存响应头**（`R3` / `AC-03`，防止链接撤销或过期后浏览器从本地缓存重放图形内容）：
  ```http
  Cache-Control: no-store, no-cache, must-revalidate
  Pragma: no-cache
  Expires: 0
  ```

---

## 3. 接口总览与需求追踪矩阵

全系统共规划 **7 大模块、44 个标准 RESTful 接口**，完整覆盖课程要求的 26 项必做功能（`A1–F2`）、2 项补充功能（`P1–P2`）及前端原型的全部交互入口：

| 模块 | 方法 | 接口路径 | 第一层权限点（T6-L1） | 第二层资源边界（T6-L2） | 对应需求 | 原型对应位置 |
| --- | --- | --- | --- | --- | --- | --- |
| 认证 | `POST` | `/api/v1/auth/login` | 匿名公开 | 校验账号启用状态与密码哈希 | A1, R1, T5 | 登录页表单 |
| 认证 | `POST` | `/api/v1/auth/logout` | 已登录 | 注销当前会话令牌 | A1, T5, N2 | 侧栏账号菜单「退出登录」 |
| 个人账号 | `GET` | `/api/v1/users/me` | 已登录 | 仅本人当前身份与生效权限集 | A1, A4, P2 | 应用初始化与路由守卫 |
| 个人账号 | `PUT` | `/api/v1/users/me/password` | 已登录 | 仅本人，校验原密码并吊销旧令牌 | A1, T5 | 个人设置「修改密码」弹窗 |
| 个人账号 | `PATCH` | `/api/v1/users/me/preferences` | 已登录 | 仅本人绘图偏好 | P2 | 个人设置「默认显示网格」开关 |
| 个人账号 | `GET` | `/api/v1/users/lookup` | `diagram.share` 或 `diagram.transfer` | 仅返回启用中的候选普通用户公开摘要 | E3, E4 | 分享弹窗候选账号下拉列表 |
| 文件夹 | `GET` | `/api/v1/folders` | 已登录 | 仅本人创建的文件夹 | C1 | 侧栏「我的文件夹」与工作台 |
| 文件夹 | `POST` | `/api/v1/folders` | 已登录 | 归属当前用户，同名唯一 | C1 | 「新建文件夹」弹窗 |
| 文件夹 | `PATCH` | `/api/v1/folders/{folderId}` | 已登录 | 仅文件夹所有者 | C1 | 文件夹菜单「重命名」 |
| 文件夹 | `DELETE` | `/api/v1/folders/{folderId}` | 已登录 | 仅文件夹所有者；其下图置为根目录 | C1, R9 | 文件夹菜单「删除文件夹」 |
| 图文档 | `GET` | `/api/v1/diagrams` | 已登录 | 仅本人拥有或获有效协作授权的活跃图 | B7, C3, R2 | 我的图、我的协作、文件夹页、全局搜索页 |
| 图文档 | `POST` | `/api/v1/diagrams` | `diagram.create` | 归属当前用户，校验目标文件夹归属 | B1, R2, P2 | 「新建流程图」弹窗 |
| 图文档 | `POST` | `/api/v1/diagrams/import` | `diagram.create` | 归属当前用户，原样保存 ≤5 MB XML | F2, R10, T4 | 「导入 .drawio」弹窗 |
| 图文档 | `GET` | `/api/v1/diagrams/{diagramId}` | 已登录 | 所有者，或非管理员的查看/编辑协作者 | B2, R4, T4, T6 | 编辑器画布加载与只读模式 |
| 图文档 | `PUT` | `/api/v1/diagrams/{diagramId}/content` | `diagram.edit_own` 或 `diagram.edit_shared` | 所有者或编辑协作者；校验 `baseVersion` | B3, D1, P1, R6, R7, R10 | 编辑器「保存」与冲突弹窗 |
| 图文档 | `PATCH` | `/api/v1/diagrams/{diagramId}` | `diagram.edit_own` | 仅流程图所有者 | B4, R4 | 图卡片菜单「重命名」 |
| 图文档 | `PUT` | `/api/v1/diagrams/{diagramId}/folder` | `diagram.edit_own` | 仅流程图所有者，目标文件夹须归本人 | C2, R4, R9 | 图卡片菜单「移动到文件夹」 |
| 图文档 | `POST` | `/api/v1/diagrams/{diagramId}/copy` | `diagram.create` 且（`edit_own` 或 `edit_shared`） | 所有者或编辑协作者；新副本归调用者 | B5, R2, R4 | 图菜单/编辑器「另存为副本」 |
| 图文档 | `GET` | `/api/v1/diagrams/{diagramId}/export` | `diagram.edit_own` 或 `diagram.edit_shared` | 所有者或编辑协作者（查看协作者禁调） | F1, R10, T8 | 编辑器「导出 → .drawio」 |
| 图文档 | `DELETE` | `/api/v1/diagrams/{diagramId}` | `diagram.delete_own` | 仅流程图所有者；软删除并撤销旧分享链接 | B6, R8 | 图卡片菜单「移入回收站」 |
| 历史版本 | `GET` | `/api/v1/diagrams/{diagramId}/versions` | `diagram.edit_own` 或 `diagram.edit_shared` | 所有者或编辑协作者 | D1, D2, R7 | 编辑器右侧「历史版本」抽屉 |
| 历史版本 | `GET` | `/api/v1/diagrams/{diagramId}/versions/{versionNumber}` | `diagram.edit_own` 或 `diagram.edit_shared` | 所有者或编辑协作者；仅限保留中的 20 版内 | D2, R7 | 历史版本抽屉点击单版预览 |
| 历史版本 | `POST` | `/api/v1/diagrams/{diagramId}/versions/{versionNumber}/rollback` | `diagram.edit_own` 或 `diagram.edit_shared` | 所有者或编辑协作者；生成新当前版本 | D2, R7 | 历史版本预览栏「回滚到此版本」 |
| 回收站 | `GET` | `/api/v1/recycle-bin/diagrams` | 已登录 | 仅本人回收站内未满 30 天的图 | D3, R8 | 侧栏「回收站」列表页 |
| 回收站 | `POST` | `/api/v1/recycle-bin/diagrams/{diagramId}/restore` | `diagram.restore` | 仅本人回收站内的图 | D3, R8 | 回收站行操作「还原」 |
| 回收站 | `DELETE` | `/api/v1/recycle-bin/diagrams/{diagramId}` | `diagram.delete_own` | 仅本人回收站内的图，校验二次确认口令 | D3, R8 | 回收站「彻底删除」确认弹窗 |
| 分享协作 | `GET` | `/api/v1/diagrams/{diagramId}/share-links` | `diagram.share` | 仅流程图所有者 | E5, R3 | 分享弹窗「分享链接」页签 |
| 分享协作 | `POST` | `/api/v1/diagrams/{diagramId}/share-links` | `diagram.share` | 仅流程图所有者，且图已保存至少 1 版 | E1, R3 | 分享弹窗「生成链接」表单 |
| 分享协作 | `DELETE` | `/api/v1/diagrams/{diagramId}/share-links/{linkId}` | `diagram.share` | 仅流程图所有者 | E1, R3 | 分享弹窗「撤销」按钮 |
| 匿名分享 | `GET` | `/api/v1/shares/{token}` | 匿名公开（检查 `Guest` 的 `diagram.view_shared`） | 校验令牌存在、未撤销、未过期、图未回收 | E2, E5, R1, R3, T7 | 访客只读页 `#/shared/{token}` |
| 分享协作 | `GET` | `/api/v1/diagrams/{diagramId}/collaborators` | `diagram.share` | 仅流程图所有者 | E5, R4 | 分享弹窗「协作者」页签 |
| 分享协作 | `POST` | `/api/v1/diagrams/{diagramId}/collaborators` | `diagram.share` | 仅所有者；目标用户须为非管理员启用账号 | E3, R4 | 分享弹窗「添加协作者」 |
| 分享协作 | `PATCH` | `/api/v1/diagrams/{diagramId}/collaborators/{userId}` | `diagram.share` | 仅流程图所有者 | E3, R4 | 协作者行权限下拉切换 |
| 分享协作 | `DELETE` | `/api/v1/diagrams/{diagramId}/collaborators/{userId}` | `diagram.share` | 仅流程图所有者 | E3, R4 | 协作者行「移除」按钮 |
| 所有权 | `POST` | `/api/v1/diagrams/{diagramId}/transfer` | `diagram.transfer` | 仅所有者；原所有者降为编辑，撤销旧链接 | E4, R5 | 分享弹窗「转交所有权」页签 |
| 管理后台 | `GET` | `/api/v1/admin/users` | `admin.user_manage` | 全站账号管理视图（含统计卡片摘要） | A2 | 管理后台「用户管理」页 |
| 管理后台 | `POST` | `/api/v1/admin/users` | `admin.user_manage` | 创建新用户，默认授予 `User` 角色 | A2 | 用户管理「新增用户」弹窗 |
| 管理后台 | `PATCH` | `/api/v1/admin/users/{userId}/status` | `admin.user_manage` | 启停非本人账号，停用即时吊销活跃令牌 | A2, T5 | 用户管理行操作「停用 / 启用」 |
| 管理后台 | `PUT` | `/api/v1/admin/users/{userId}/password` | `admin.user_manage` | 重置账号密码并即时吊销其活跃令牌 | A2, T5 | 用户管理行操作「重置密码」 |
| 管理后台 | `PUT` | `/api/v1/admin/users/{userId}/roles` | `admin.user_manage` | 维护 `User` / `Admin` 角色绑定关系 | A5 | 用户管理行操作「分配角色」 |
| 管理后台 | `GET` | `/api/v1/admin/roles` | `admin.user_manage` | 查看固定三角色与 11 项权限配置矩阵 | A3, A4 | 管理后台「角色权限」页 |
| 管理后台 | `PUT` | `/api/v1/admin/roles/{roleCode}/permissions` | `admin.user_manage` | 仅允许开关该角色矩阵勾选项，拒绝空白项 | A4 | 角色权限矩阵开关 |
| 管理后台 | `GET` | `/api/v1/admin/diagrams` | `admin.metadata_view` | 全站图元数据，**物理剔除 XML 与缩略图** | 二、N1, P1 | 管理后台「图文档信息」页 |
| 管理后台 | `GET` | `/api/v1/admin/audit-logs` | `admin.log_view` | 全站审计日志筛选查询 | A6 | 管理后台「操作日志」页 |

---

## 4. 认证与个人账号模块（Auth & Users）

### 4.1 用户登录

- **接口**：`POST /api/v1/auth/login`
- **需求对应**：`A1`、`R1`、`T5`
- **认证与权限**：匿名公开
- **请求体**：
  ```json
  {
    "username": "lin",
    "password": "Password123!"
  }
  ```
  - `username`（`string`，必填）：登录账号，忽略首尾空格后按大小写不敏感匹配。
  - `password`（`string`，必填）：登录密码。
- **成功响应（`200 OK`）**：
  ```json
  {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6...",
    "expiresAt": "2026-12-14T02:08:08Z",
    "user": {
      "id": "8b6e7f12-3c4a-4e89-9a1b-123456789001",
      "username": "lin",
      "name": "林晓",
      "roles": ["User"],
      "permissions": [
        "diagram.create",
        "diagram.edit_own",
        "diagram.delete_own",
        "diagram.share",
        "diagram.transfer",
        "diagram.restore",
        "diagram.edit_shared"
      ],
      "isActive": true,
      "preferences": {
        "defaultShowGrid": true
      }
    }
  }
  ```
- **审计日志**：登录成功后记录操作日志 `action = "登录系统"`，`target = "{user.name}（@{user.username}）"`（如 `"林晓（@lin）"`）。
- **错误响应**：
  - `401 INVALID_CREDENTIALS`：账号不存在或密码错误（统一提示「账号或密码不正确。」，不区分账号是否存在以防枚举）。
  - `403 ACCOUNT_DISABLED`：账号存在且密码正确，但已被管理员停用（「该账号已被停用，请联系系统管理员。」）。

### 4.2 退出登录

- **接口**：`POST /api/v1/auth/logout`
- **需求对应**：`A1`、`T5`、`N2`
- **认证与权限**：需要有效 `Bearer Token`
- **业务逻辑**：服务端立即将当前请求携带的会话令牌标记为已注销。此后任何继续携带该令牌访问受保护接口的请求必须返回 `401 UNAUTHORIZED`。
- **成功响应**：`204 No Content`

### 4.3 获取当前登录用户信息

- **接口**：`GET /api/v1/users/me`
- **需求对应**：`A1`、`A4`、`P2`
- **认证与权限**：需要有效 `Bearer Token`
- **业务逻辑**：用于浏览器刷新后恢复工作台状态，并拉取当前账号最新的角色及**实时生效的权限点列表**（反映管理员在 `A4` 中的最新授权变更）。
- **成功响应（`200 OK`）**：结构与登录响应中的 `user` 对象（`CurrentUserDto`）完全一致。

### 4.4 修改本人登录密码

- **接口**：`PUT /api/v1/users/me/password`
- **需求对应**：`A1`、`T5`
- **认证与权限**：需要有效 `Bearer Token`
- **请求体**：
  ```json
  {
    "currentPassword": "OldPassword123!",
    "newPassword": "NewPassword456!"
  }
  ```
  - `currentPassword`（`string`，必填）：当前登录密码。
  - `newPassword`（`string`，必填）：新密码，长度 `8–64` 位，且不得与当前密码相同。
- **业务逻辑**：
  1. 核验 `currentPassword` 与存储哈希一致，否则返回 `401 INVALID_CREDENTIALS`（「当前密码不正确。」）。
  2. 重新生成随机盐并保存新密码哈希。
  3. **立即吊销该用户此前签发的全部历史令牌**（含当前请求使用的旧令牌），同时签发并返回一枚全新的 `accessToken` 供当前客户端平滑续期（旧令牌重放访问立即返回 `401`）。
  4. 记录操作日志：`action = "修改密码"`，`target = "{user.name}（@{user.username}）"`（如 `"林晓（@lin）"`）。
- **成功响应（`200 OK`）**：
  ```json
  {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6...",
    "expiresAt": "2026-12-14T02:30:00Z"
  }
  ```

### 4.5 更新个人绘图偏好

- **接口**：`PATCH /api/v1/users/me/preferences`
- **需求对应**：`P2`（网格默认设置）
- **认证与权限**：需要有效 `Bearer Token`
- **请求体**：
  ```json
  {
    "defaultShowGrid": false
  }
  ```
- **业务逻辑**：仅更新该账号此后新建空白流程图时的默认网格初始化偏好，**不得修改任何已创建流程图现有的 `showGrid` 状态**（`P2` / `AC-10`）。
- **成功响应（`200 OK`）**：
  ```json
  {
    "defaultShowGrid": false
  }
  ```

### 4.6 检索候选普通用户（供协作与转交选择）

- **接口**：`GET /api/v1/users/lookup`
- **需求对应**：`E3`、`E4`
- **认证与权限**：第一层要求持有 `diagram.share` **或** `diagram.transfer` 权限点（普通用户无 `admin.user_manage` 权限，通过本受限端点在分享弹窗中选择目标用户）。
- **查询参数（Query）**：
  - `keyword`（`string`，可选）：按显示姓名或登录账号模糊检索；未传时返回前 `50` 名可选用户。
  - `purpose`（`string`，可选，默认 `"collaborator"`）：
    - `"collaborator"`：用于添加协作者，自动排除当前登录用户本人、已停用账号，以及**所有持有 `Admin` 角色的账号**（遵守角色边界 2.1：管理员不得读取他人图形内容）。
    - `"transfer"`：用于转交所有权，自动排除当前登录用户本人与已停用账号，仅返回持有 `User` 角色的启用账号。
  - `excludeDiagramId`（`string`，UUID，可选）：传入且 `purpose=collaborator` 时，自动排除已在该图协作者清单中的用户。
- **成功响应（`200 OK`）**：仅返回最小公开身份字段，不暴露角色明细、状态或管理信息：
  ```json
  {
    "items": [
      {
        "id": "8b6e7f12-3c4a-4e89-9a1b-123456789002",
        "username": "chen",
        "name": "陈屿"
      },
      {
        "id": "8b6e7f12-3c4a-4e89-9a1b-123456789003",
        "username": "zhou",
        "name": "周宁"
      }
    ]
  }
  ```

---

## 5. 个人文件夹模块（Folders）

### 5.1 获取个人文件夹列表

- **接口**：`GET /api/v1/folders`
- **需求对应**：`C1`
- **认证与权限**：需要有效 `Bearer Token`（仅返回 `ownerId == currentUserId` 的文件夹）
- **成功响应（`200 OK`）**：
  ```json
  {
    "items": [
      {
        "id": "f1a2b3c4-1111-4000-8000-000000000001",
        "name": "产品设计",
        "color": "teal",
        "diagramCount": 4,
        "createdAt": "2026-12-01T08:00:00Z",
        "updatedAt": "2026-12-10T09:30:00Z"
      }
    ]
  }
  ```
  - `diagramCount`：仅统计该文件夹下由当前用户拥有且未移入回收站（`deletedAt == null`）的流程图数量。

### 5.2 新建文件夹

- **接口**：`POST /api/v1/folders`
- **需求对应**：`C1`
- **认证与权限**：需要有效 `Bearer Token`
- **请求体**：
  ```json
  {
    "name": "课程作业",
    "color": "cobalt"
  }
  ```
  - `name`（`string`，必填）：去除首尾空白后 `1–60` 字符；同一用户下名称不得重复（重复返回 `409 DUPLICATE_RESOURCE`：「已存在同名文件夹，请换一个名称。」）。
  - `color`（`string`，可选）：取值 `"teal" | "cobalt" | "amber" | "terracotta" | "indigo" | "slate"`；缺省时由服务端按用户现有文件夹数轮询分配。
- **审计日志**：`action = "新建文件夹"`，`target = name`
- **成功响应（`201 Created`）**：返回新建的 `FolderDto`（`diagramCount: 0`）。

### 5.3 重命名或更新文件夹

- **接口**：`PATCH /api/v1/folders/{folderId}`
- **需求对应**：`C1`
- **认证与权限**：已登录；第二层校验 `folder.ownerId == currentUserId`
- **请求体**：
  ```json
  {
    "name": "期末课程作业",
    "color": "cobalt"
  }
  ```
  - `name`（`string`，必填）：`1–60` 字符，同一用户下排除自身后不得重名。
  - `color`（`string`，可选）：更新文件夹色标。
- **审计日志**：`action = "重命名文件夹"`，`target = name`
- **成功响应（`200 OK`）**：返回更新后的 `FolderDto`。

### 5.4 删除文件夹

- **接口**：`DELETE /api/v1/folders/{folderId}`
- **需求对应**：`C1`、`R9`
- **认证与权限**：已登录；第二层校验 `folder.ownerId == currentUserId`
- **业务逻辑（R9）**：在单个数据库事务中，将该文件夹下全部流程图的 `folderId` 置为 `null`（自动移回根目录，包含活跃图及回收站中仍引用该文件夹的图，严禁连带删除任何流程图或其历史版本），随后物理删除该文件夹记录。
- **审计日志**：`action = "删除文件夹"`，`target = folder.name`
- **成功响应**：`204 No Content`

---

## 6. 图文档核心模块（Diagrams）

### 6.1 分页查询与全局搜索流程图列表

- **接口**：`GET /api/v1/diagrams`
- **需求对应**：`B7`（我的图列表：搜索、排序、分页、空态）、`C3`（全局搜索：按标题、创建时间范围、所属文件夹）、`R2`、`P1`
- **认证与权限**：需要有效 `Bearer Token`；服务端严格限定在当前用户有权访问且未移入回收站（`deletedAt == null`）的范围内查询，**列表项严禁携带原始大字段 `xml`**。
- **查询参数（Query）**：

| 参数名 | 类型 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `scope` | `string` | `"owned"` | 查询范围：`"owned"`（仅本人拥有，用于「我的图」和文件夹详情页）；`"collaborated"`（仅受邀参与协作的他人图，用于「我的协作」；若当前用户持有 `Admin` 角色恒返回空列表）；`"all"`（本人拥有 + 参与协作，用于 `C3` 全局搜索） |
| `keyword` | `string` | `""` | 按流程图标题模糊匹配（最大 `100` 字符，大小写不敏感） |
| `folderId` | `string` | `""` | 文件夹筛选：空字符串表示不限；传固定字面量 `"root"` 表示仅筛根目录（`folderId == null`）；传文件夹 `UUID` 表示仅筛指定文件夹 |
| `createdFrom` | `string` | `""` | 创建起始日期 `YYYY-MM-DD`（含当日 `00:00:00`） |
| `createdTo` | `string` | `""` | 创建结束日期 `YYYY-MM-DD`（含当日 `23:59:59`；若早于 `createdFrom` 返回 `400 VALIDATION_ERROR`） |
| `sortBy` | `string` | `"updatedAt"` | 排序字段：`"updatedAt"`（最近更新）、`"createdAt"`（最近创建）、`"title"`（按名称中文拼音/字典序） |
| `sortOrder` | `string` | 自动 | `"desc"` 或 `"asc"`；未传时日期字段默认 `"desc"`，`title` 默认 `"asc"` |
| `page` | `integer` | `1` | 页码（`>= 1`） |
| `pageSize` | `integer` | `8` | 每页数量（`1–100`） |
| `includeThumbnails` | `boolean` | `true` | 是否在列表项中返回 `thumbnail` 缩略图字段；默认 `true` 完整返回封面预览，传 `false` 时服务端 SQL 投影直接省略缩略图大字段（返回 `thumbnail: null`），供前端副本命名去重等轻量元数据拉取场景降低云端传输体积 |

- **成功响应（`200 OK`）**：
  ```json
  {
    "items": [
      {
        "id": "d1000000-0000-4000-8000-000000000001",
        "title": "用户注册流程",
        "theme": "teal",
        "folderId": "f1a2b3c4-1111-4000-8000-000000000001",
        "folderName": "产品设计",
        "owner": {
          "id": "8b6e7f12-3c4a-4e89-9a1b-123456789001",
          "username": "lin",
          "name": "林晓"
        },
        "isOwner": true,
        "accessLevel": "owner",
        "canEdit": true,
        "currentVersion": 3,
        "sizeBytes": 4820,
        "showGrid": true,
        "thumbnail": "data:image/svg+xml;base64,PHN2ZyB4bWxucz0...",
        "activeShareLinkCount": 2,
        "collaboratorCount": 2,
        "createdAt": "2026-12-10T02:00:00Z",
        "updatedAt": "2026-12-13T00:50:00Z"
      }
    ],
    "total": 10,
    "page": 1,
    "pageSize": 8,
    "totalPages": 2
  }
  ```
  - **字段隐私约束**：当 `isOwner == false`（协作图）时，必须满足：`isOwner: false`（`B7` 验收判据：仅有协作权限的图不得标为本人拥有），且 `folderId: null`、`folderName: null`、`activeShareLinkCount: 0`、`collaboratorCount: 0`（不向协作者泄露所有者的私人文件夹结构与分享状态）。

### 6.2 新建空白流程图

- **接口**：`POST /api/v1/diagrams`
- **需求对应**：`B1`、`R2`、`P2`
- **认证与权限**：
  - 第一层：`diagram.create`
  - 第二层：若传入非空 `folderId`，校验该文件夹存在且归属当前用户本人
- **请求体**：
  ```json
  {
    "title": "订单履约流程",
    "folderId": "f1a2b3c4-1111-4000-8000-000000000001",
    "theme": "teal"
  }
  ```
  - `title`（`string`，必填）：去除首尾空白后 `1–100` 字符；同一所有者名下未移入回收站的活跃流程图（`deletedAt == null`）不得重名。
  - `folderId`（`string | null`，可选）：归属文件夹 UUID，`null` 或省略表示置于根目录。
  - `theme`（`string`，可选）：色标，缺省继承文件夹色标或默认 `"teal"`。
- **业务逻辑**：
  - 校验当前用户活跃流程图（`ownerId == currentUserId && deletedAt == null`）中不存在同名标题（去除首尾空白后精确匹配），若重名立即返回 `409 DUPLICATE_RESOURCE`（「已存在同名流程图，请换一个名称。」）。
  - 新图默认完全私有（`collaborators = []`、`shareLinks = []`），`ownerId = creatorId = currentUserId`。
  - 画布 `showGrid` 初始值取自当前用户的 `preferences.defaultShowGrid`（`P2`）。
  - 初始 `currentVersion = 0`、`sizeBytes = 0`、`xml = null`，待进入编辑器首次保存时生成第 1 版。
  - 记录操作日志：`action = "新建流程图"`，`target = title`。
- **成功响应（`201 Created`）**：返回新建图的 `DiagramDetailDto`（`currentVersion: 0`，`xml: null`）。
- **错误响应**：
  - `409 DUPLICATE_RESOURCE`：当前用户活跃流程图中已存在同名图（「已存在同名流程图，请换一个名称。」）。

### 6.3 导入 `.drawio` 文件创建新流程图

- **接口**：`POST /api/v1/diagrams/import`
- **需求对应**：`F2`、`R2`、`R10`、`T4`、`AC-08`
- **认证与权限**：
  - 第一层：`diagram.create`
  - 第二层：若传入 `folderId`，须归属当前用户本人
- **请求格式**：`multipart/form-data`
  - `file`（`File`，必填）：`.drawio` 后缀文件，大小须在 `1 B` 至 `5 MB`（`5,242,880 B`）之间，内容须为合法 UTF-8 字节序列（拒绝乱码二进制文件，返回 `400 VALIDATION_ERROR`；超过 5 MB 返回 `413 PAYLOAD_TOO_LARGE`）。
  - `folderId`（`string`，可选）：目标个人文件夹 UUID，缺省存入根目录。
  - `title`（`string`，可选）：可选表单字段，指定导入后的流程图标题（去除首尾空白后 `1–100` 字符）；未传或为空白时自动截取上传文件名去掉 `.drawio` 后缀（截断至 `100` 字符，若为空则默认 `"导入的流程图"`）。
- **业务逻辑（同名校验与 R10 原样往返红线）**：
  - 确定最终 `title` 后，校验当前用户活跃流程图（`ownerId == currentUserId && deletedAt == null`）中不存在同名标题，冲突时返回 `409 DUPLICATE_RESOURCE`（「已存在同名流程图，请换一个名称。」）。
  - 服务端按 UTF-8 原样读取文件字节流并作为新建私有图的第 `1` 版（`currentVersion = 1`）完整落库，**严禁使用 `XmlDocument` / `XDocument` 解析、校验、格式化、去空白或改写任何字符**，确保后续导出 `.drawio` 时与上传源文件逐字节一致（`AC-08`）。
  - 记录操作日志：`action = "导入流程图"`，`target = title`。
- **成功响应（`201 Created`）**：返回新建图的 `DiagramDetailDto`（`currentVersion: 1`，含原样 `xml`）。
- **错误响应**：
  - `400 VALIDATION_ERROR`：未上传文件、非 `.drawio` 后缀、非合法 UTF-8 文本或自定义标题超长。
  - `409 DUPLICATE_RESOURCE`：当前用户活跃流程图中已存在同名图（「已存在同名流程图，请换一个名称。」）。
  - `413 PAYLOAD_TOO_LARGE`：文件大小超过 5 MB 上限。

### 6.4 获取流程图详情（打开编辑器）

- **接口**：`GET /api/v1/diagrams/{diagramId}`
- **需求对应**：`B2`、`R4`、`R8`、`R10`、`T4`、`T6`
- **认证与权限**：
  - 第一层：已登录
  - 第二层：图存在且 `deletedAt == null`；当前用户为所有者，或为非管理员身份的查看/编辑协作者（否则返回 `403 RESOURCE_ACCESS_DENIED` 或 `404 RESOURCE_NOT_FOUND`）。
- **成功响应（`200 OK`）**：
  ```json
  {
    "id": "d1000000-0000-4000-8000-000000000001",
    "title": "用户注册流程",
    "theme": "teal",
    "folderId": "f1a2b3c4-1111-4000-8000-000000000001",
    "folderName": "产品设计",
    "owner": {
      "id": "8b6e7f12-3c4a-4e89-9a1b-123456789001",
      "username": "lin",
      "name": "林晓"
    },
    "isOwner": true,
    "accessLevel": "owner",
    "canEdit": true,
    "capabilities": {
      "canEdit": true,
      "canSave": true,
      "canCopy": true,
      "canExport": true,
      "canViewVersions": true,
      "canManageShare": true,
      "canTransfer": true,
      "canDelete": true
    },
    "currentVersion": 3,
    "sizeBytes": 4820,
    "showGrid": true,
    "thumbnail": "data:image/svg+xml;base64,PHN2ZyB4bWxucz0...",
    "activeShareLinkCount": 2,
    "collaboratorCount": 2,
    "xml": "<mxfile><diagram name=\"第 1 页\">...</diagram></mxfile>",
    "createdAt": "2026-12-10T02:00:00Z",
    "updatedAt": "2026-12-13T00:50:00Z"
  }
  ```
  - 查看协作者打开时：`accessLevel = "view"`，`canEdit = false`，`capabilities` 中除只读查看外的写入、版本、复制、导出、分享开关均为 `false`，前端编辑器据此挂载为只读预览模式（`B2` / `R4`）。

### 6.5 保存流程图内容（生成版本快照与并发冲突检测）

- **接口**：`PUT /api/v1/diagrams/{diagramId}/content`
- **需求对应**：`B3`、`D1`、`P1`、`R4`、`R6`、`R7`、`R8`、`R10`、`T4`、`N3`、`N4`
- **认证与权限**：
  - 第一层：`diagram.edit_own` **或** `diagram.edit_shared`
  - 第二层：图未处于回收站（`deletedAt == null`，已打开编辑器的协作者在图被移入回收站后保存须被拒绝，`R8`）；若为所有者须持有 `diagram.edit_own`，若为非管理员编辑协作者须当前仍在协作者列表中为 `edit` 且持有 `diagram.edit_shared`（权限被降为 `view` 或被移除后立即拒绝保存，`R4`）。
- **请求体**：
  ```json
  {
    "baseVersion": 3,
    "forceOverwrite": false,
    "xml": "<mxfile><diagram name=\"第 1 页\">...</diagram></mxfile>",
    "showGrid": true,
    "thumbnail": "data:image/svg+xml;base64,PHN2ZyB4bWxucz0..."
  }
  ```
  - `baseVersion`（`integer`，必填，`>= 0`）：编辑器加载该图时的版本号（新建空白图首次保存传 `0`）。
  - `forceOverwrite`（`boolean`，可选，默认 `false`）：检测到冲突后，用户明确点击「覆盖并保存新版本」时传 `true`（或将 `baseVersion` 更新为冲突响应告知的 `currentVersion` 重新提交）。
  - `xml`（`string`，必填）：原始 `.drawio` XML 字符串，UTF-8 字节长度须在 `1 B` 至 `5 MB` 之间；**服务端原样写入，不做任何 XML 解析或改写（R10）**。
  - `showGrid`（`boolean`，可选）：更新该图自身的网格显示状态。
  - `thumbnail`（`string | null`，可选）：由浏览器端生成的轻量缩略图（SVG 或 PNG Data URL，建议限制 `<= 256 KB`），保存成功后更新封面预览（`P1`）。
- **并发控制与版本淘汰逻辑（R6 & R7）**：
  1. 在数据库行锁/乐观并发控制下读取当前最新版本号 `currentVersion`。
  2. 若 `baseVersion != currentVersion && !forceOverwrite`：
     - **严禁写入任何数据或新增版本**；
     - 立即返回 `409 Conflict`：
       ```json
       {
         "code": "VERSION_CONFLICT",
         "message": "当前画布基于 v2，系统最新已保存至 v3。请选择放弃修改并载入最新版，或确认覆盖保存为新版本。",
         "details": {
           "baseVersion": 2,
           "currentVersion": 3,
           "updatedAt": "2026-12-13T01:45:00Z",
           "lastAuthorName": "陈屿"
         }
       }
       ```
  3. 校验通过（或 `forceOverwrite == true`）时：
     - 生成新版本 `newVersion = currentVersion + 1`，写入版本历史表；
     - 若该图在版本历史表中的记录数超过 `20` 条，按版本号升序删除最早超出部分，**仅保留最近 20 版**（注意：固定版本分享链接所持有的独立分享副本存储于独立快照表，不受编辑历史淘汰影响，`R3.1`）；
     - 同步更新主表的 `currentVersion`、`sizeBytes`、`showGrid`、`thumbnail`、`updatedAt`；
     - 记录操作日志：`action = "保存流程图"`，`target = diagram.title`。
- **成功响应（`200 OK`）**：
  ```json
  {
    "diagramId": "d1000000-0000-4000-8000-000000000001",
    "currentVersion": 4,
    "sizeBytes": 5104,
    "showGrid": true,
    "updatedAt": "2026-12-13T02:10:00Z"
  }
  ```

### 6.6 重命名流程图

- **接口**：`PATCH /api/v1/diagrams/{diagramId}`
- **需求对应**：`B4`、`R4`
- **认证与权限**：
  - 第一层：`diagram.edit_own`
  - 第二层：图未移入回收站，且**仅限所有者本人**（`ownerId == currentUserId`，编辑协作者调用返回 `403 RESOURCE_ACCESS_DENIED`）。
- **请求体**：
  ```json
  {
    "title": "用户注册与实名认证流程"
  }
  ```
  - `title`（`string`，必填）：去除首尾空白后 `1–100` 字符；排除当前图自身（`id != diagramId`）后，不得与当前用户其他活跃流程图（`deletedAt == null`）重名。
- **审计日志**：`action = "重命名流程图"`，`target = title`
- **成功响应（`200 OK`）**：返回更新后的 `DiagramSummaryDto`。
- **错误响应**：
  - `409 DUPLICATE_RESOURCE`：当前用户其他活跃流程图中已存在同名图（「已存在同名流程图，请换一个名称。」）。

### 6.7 移动流程图至文件夹或根目录

- **接口**：`PUT /api/v1/diagrams/{diagramId}/folder`
- **需求对应**：`C2`、`R4`、`R9`
- **设计说明**：将文件夹归属独立为 `PUT .../folder` 子资源端点，避免在 C# `System.Text.Json` 反序列化时混淆「未传 `folderId`（仅重命名）」与「显式传 `folderId: null`（移出至根目录）」。
- **认证与权限**：
  - 第一层：`diagram.edit_own`
  - 第二层：图未移入回收站且**仅限所有者本人**；若 `folderId != null`，目标文件夹须存在且 `folder.ownerId == currentUserId`。
- **请求体**：
  ```json
  {
    "folderId": null
  }
  ```
  - 传入文件夹 `UUID` 表示移入该文件夹；传入 `null` 表示移回根目录。
- **审计日志**：`action = "移动流程图"`，`target = diagram.title`
- **成功响应（`200 OK`）**：返回更新后的 `DiagramSummaryDto`。

### 6.8 复制流程图（另存为个人副本）

- **接口**：`POST /api/v1/diagrams/{diagramId}/copy`
- **需求对应**：`B5`、`R2`、`R4`
- **认证与权限**：
  - 第一层：须持有 `diagram.create`，且持有 `diagram.edit_own` 或 `diagram.edit_shared`
  - 第二层：源图未移入回收站；调用者须为源图所有者（持有 `edit_own`）或非管理员编辑协作者（持有 `edit_shared`）；查看协作者无权复制。若指定 `folderId`，该文件夹须归调用者本人所有。
- **请求体**：
  ```json
  {
    "title": "入职资料办理流程 (2)",
    "folderId": null
  }
  ```
  - `title`（`string`，可选）：
    - 若显式传入非空白名称：去除首尾空白后须为 `1–100` 字符，且不得与调用者名下现有活跃流程图（`deletedAt == null`）重名（冲突返回 `409 DUPLICATE_RESOURCE`：「已存在同名流程图，请换一个名称。」）；
    - 若未传或为空白：服务端自动剥离源图标题末尾可能已有的 ` 副本`、` 副本 N`、` (N)`、`（N）` 后缀得到基准标题 `baseTitle`，结合调用者名下现有活跃图标题集合，从 `2` 起智能递增生成第一个不冲突的 `"{baseTitle} (2)"`、`"{baseTitle} (3)"`……（确保总长度不超过 `100` 字符，杜绝 `副本 副本` 叠加）。
  - `folderId`（`string | null`，可选）：调用者本人的目标文件夹 UUID，默认 `null`（根目录）。
- **业务逻辑**：
  - 创建一张全新的独立流程图，`ownerId = creatorId = currentUserId`，默认私有（不继承源图的任何协作者或分享链接，`R2`）。
  - 若源图已有已保存版本（`currentVersion >= 1`），原样拷贝源图当前最新版本的 `xml`、`thumbnail`、`showGrid` 作为新副本的第 `1` 版（`currentVersion = 1`）；若源图尚未保存过内容（`currentVersion == 0`），则副本 `currentVersion = 0`。
  - 记录操作日志：`action = "复制流程图"`，`target = newDiagram.title`。
- **成功响应（`201 Created`）**：返回新建副本的 `DiagramDetailDto`。
- **错误响应**：
  - `409 DUPLICATE_RESOURCE`：显式传入的副本标题与调用者现有活跃图重名（「已存在同名流程图，请换一个名称。」）。

### 6.9 导出 `.drawio` 原始文件

- **接口**：`GET /api/v1/diagrams/{diagramId}/export`
- **需求对应**：`F1`、`R4`、`R10`、`T8`、`N1`、`AC-08`
- **职责边界说明（T8）**：
  - **PNG 与 SVG 格式**：按课程技术要求 `T8` 在**浏览器端**由 draw.io 绘图内核直接渲染导出，无需请求后端转换（前端仅在 `capabilities.canExport == true` 时开放导出弹窗）。
  - **`.drawio` 格式**：调用本后端接口原样下载最近一次已保存版本的原始 XML 字节流，同时由服务端强制复核权限，防止查看协作者、管理员或无权限账号绕过界面直接请求导出（`F1` / `N1`）。
- **认证与权限**：
  - 第一层：`diagram.edit_own` **或** `diagram.edit_shared`
  - 第二层：图未移入回收站；调用者为所有者（持有 `edit_own`）或非管理员编辑协作者（持有 `edit_shared`）；**查看协作者与非所有者的管理员一律返回 `403 RESOURCE_ACCESS_DENIED`**。若 `currentVersion == 0` 返回 `400 DIAGRAM_NOT_SAVED`。
- **成功响应（`200 OK`）**：
  - 响应头：
    ```http
    Content-Type: application/xml; charset=utf-8
    Content-Disposition: attachment; filename="diagram.drawio"; filename*=UTF-8''%E7%94%A8%E6%88%B7%E6%B3%A8%E5%86%8C%E6%B5%81%E7%A8%8B.drawio
    ```
  - 响应体：与数据库中最新保存版本**逐字节完全一致**的原始 XML 内容。

### 6.10 删除流程图（移入回收站）

- **接口**：`DELETE /api/v1/diagrams/{diagramId}`
- **需求对应**：`B6`、`R4`、`R8`
- **认证与权限**：
  - 第一层：`diagram.delete_own`
  - 第二层：图当前未处于回收站（`deletedAt == null`），且**仅限所有者本人**（`ownerId == currentUserId`，协作者无权删除）。
- **业务逻辑（R8 原子事务）**：
  1. 设置 `diagram.deletedAt = UtcNow`。
  2. **立即将该图名下全部未撤销的分享链接永久标记为已撤销**（`revokedAt = UtcNow`），并清理该图关联的全部固定版本分享副本（`R3.1` / `R8`）。
  3. **保留协作者关系记录不删除**（回收站期间因 `deletedAt != null` 自动阻断协作者的一切读取和已打开编辑器的保存请求；日后还原时自动恢复原有协作权限，`R8`）。
  4. 记录操作日志：`action = "移入回收站"`，`target = diagram.title`。
- **成功响应**：`204 No Content`

---

## 7. 历史版本与回滚模块（Versions）

### 7.1 获取历史版本列表

- **接口**：`GET /api/v1/diagrams/{diagramId}/versions`
- **需求对应**：`D1`、`D2`、`R4`、`R7`
- **认证与权限**：
  - 第一层：`diagram.edit_own` **或** `diagram.edit_shared`
  - 第二层：图未移入回收站；调用者为所有者（持有 `edit_own`）或非管理员编辑协作者（持有 `edit_shared`）；查看协作者与非所有者管理员拒绝访问。
- **业务逻辑**：按版本号降序返回当前仍保留在编辑历史中的快照元数据列表（最多最近 `20` 版），**不返回单版 `xml` 大字段**以保证抽屉秒开。
- **成功响应（`200 OK`）**：
  ```json
  {
    "diagramId": "d1000000-0000-4000-8000-000000000001",
    "currentVersion": 3,
    "maxRetained": 20,
    "items": [
      {
        "versionNumber": 3,
        "isCurrent": true,
        "sizeBytes": 4820,
        "author": {
          "id": "8b6e7f12-3c4a-4e89-9a1b-123456789001",
          "username": "lin",
          "name": "林晓"
        },
        "createdAt": "2026-12-13T00:50:00Z"
      },
      {
        "versionNumber": 2,
        "isCurrent": false,
        "sizeBytes": 4210,
        "author": {
          "id": "8b6e7f12-3c4a-4e89-9a1b-123456789002",
          "username": "chen",
          "name": "陈屿"
        },
        "createdAt": "2026-12-12T18:20:00Z"
      }
    ]
  }
  ```

### 7.2 预览指定历史版本内容

- **接口**：`GET /api/v1/diagrams/{diagramId}/versions/{versionNumber}`
- **需求对应**：`D2`、`R7`、`AC-04`
- **认证与权限**：同 `7.1`（所有者或编辑协作者）
- **业务逻辑**：
  - 仅允许查询当前仍保留在最近 `20` 版编辑历史内的版本；若目标版本已被淘汰（即使仍有固定版分享链接持有其独立分享副本），历史预览入口也必须返回 `404 RESOURCE_NOT_FOUND`（`AC-04`）。
  - 纯只读预览，不改变当前版本。
- **成功响应（`200 OK`）**：
  ```json
  {
    "diagramId": "d1000000-0000-4000-8000-000000000001",
    "versionNumber": 2,
    "isCurrent": false,
    "sizeBytes": 4210,
    "showGrid": true,
    "xml": "<mxfile><diagram name=\"第 1 页\">...</diagram></mxfile>",
    "author": {
      "id": "8b6e7f12-3c4a-4e89-9a1b-123456789002",
      "username": "chen",
      "name": "陈屿"
    },
    "createdAt": "2026-12-12T18:20:00Z"
  }
  ```

### 7.3 回滚至指定历史版本

- **接口**：`POST /api/v1/diagrams/{diagramId}/versions/{versionNumber}/rollback`
- **需求对应**：`D2`、`R7`、`AC-06`
- **认证与权限**：同 `7.1`（所有者或编辑协作者）
- **请求体（可选）**：
  ```json
  {
    "thumbnail": "data:image/svg+xml;base64,PHN2ZyB4bWxucz0..."
  }
  ```
  - `thumbnail`（`string | null`，可选）：前端预览该版本时生成的封面缩略图，未传时沿用目标历史版本保存的缩略图。
- **业务逻辑（R7 非破坏式回滚红线）**：
  1. 校验 `versionNumber` 仍在当前保留的最近 20 版历史内（否则返回 `404 RESOURCE_NOT_FOUND`）；若 `versionNumber == currentVersion` 返回 `400 VALIDATION_ERROR`（「所选版本已是当前最新版本。」）。
  2. 原样读取目标版本的 `xml` 内容，**生成一个新的递增版本 `newVersion = currentVersion + 1` 并设为当前版本**，绝不删除目标版本之后的中间历史版本。
  3. 按统一的「最近 20 版」窗口裁剪：例如现有第 `1–20` 版时回滚到第 `5` 版，则生成内容与第 `5` 版一致的第 `21` 版，仅淘汰最早的第 `1` 版，保留第 `2–21` 版（`AC-06`）。
  4. 记录操作日志：`action = "回滚流程图"`，`target = diagram.title`。
- **成功响应（`200 OK`）**：
  ```json
  {
    "diagramId": "d1000000-0000-4000-8000-000000000001",
    "rolledBackFromVersion": 5,
    "currentVersion": 21,
    "sizeBytes": 4210,
    "showGrid": true,
    "xml": "<mxfile><diagram name=\"第 1 页\">...</diagram></mxfile>",
    "updatedAt": "2026-12-13T02:15:00Z"
  }
  ```

---

## 8. 回收站模块（Recycle Bin）

> **到期自动清理机制（D3 & R8）**：服务端须配置后台定时清理服务（ASP.NET Core `BackgroundService`），定期物理清除 `deletedAt <= UtcNow - 30 天` 的到期记录及其历史版本与残留关联数据；同时查询、还原接口在筛选时附加 `deletedAt > UtcNow - 30 天` 条件，确保到期瞬间立即不可见、不可还原。

### 8.1 分页获取本人回收站列表

- **接口**：`GET /api/v1/recycle-bin/diagrams`
- **需求对应**：`D3`、`R8`
- **认证与权限**：需要有效 `Bearer Token`；仅查询 `ownerId == currentUserId` 且处于 30 天保留期内的已删除流程图，按 `deletedAt` 降序排列。
- **查询参数（Query）**：`page`（默认 `1`）、`pageSize`（默认 `8`）、`keyword`（可选，按流程图标题不区分大小写模糊匹配，自动去除首尾空白）。
- **成功响应（`200 OK`）**：
  ```json
  {
    "items": [
      {
        "id": "d1000000-0000-4000-8000-000000000015",
        "title": "旧版项目排期",
        "currentVersion": 1,
        "sizeBytes": 2140,
        "deletedAt": "2026-12-11T02:00:00Z",
        "purgeAt": "2027-01-10T02:00:00Z",
        "remainingDays": 28
      }
    ],
    "total": 2,
    "page": 1,
    "pageSize": 8,
    "totalPages": 1
  }
  ```

### 8.2 还原回收站中的流程图

- **接口**：`POST /api/v1/recycle-bin/diagrams/{diagramId}/restore`
- **需求对应**：`D3`、`R8`、`AC-07`
- **认证与权限**：
  - 第一层：`diagram.restore`
  - 第二层：目标图处于回收站且未超 30 天保留期，且**仅限所有者本人**（`ownerId == currentUserId`）。
- **业务逻辑（R8 与同名冲突校验）**：
  - 还原前先检查当前用户个人工作台活跃流程图（`ownerId == currentUserId && deletedAt == null`）中是否已存在与该图同名的流程图；若存在同名冲突，拒绝还原并返回 `409 DUPLICATE_RESOURCE`（`「个人工作台中已存在同名流程图「{diagram.title}」，请先将现有同名图重命名后再还原。」`）。
  - 将 `diagram.deletedAt` 置回 `null`；若原所属文件夹在此期间已被删除，则 `folderId` 保持 `null`（位于根目录）。
  - 移入回收站前已存在的有效协作者权限自动恢复可用；**移入回收站时已永久撤销的旧分享链接保持失效状态，不予恢复**（所有者可在还原后创建新链接）。
  - 记录操作日志：`action = "还原流程图"`，`target = diagram.title`。
- **成功响应（`200 OK`）**：返回还原后的 `DiagramSummaryDto`。
- **错误响应**：
  - `409 DUPLICATE_RESOURCE`：个人工作台中已存在同名活跃流程图，须先重命名现有图后再还原。

### 8.3 彻底删除回收站中的流程图

- **接口**：`DELETE /api/v1/recycle-bin/diagrams/{diagramId}`
- **需求对应**：`D3`、`R8`、`AC-07`
- **认证与权限**：
  - 第一层：`diagram.delete_own`
  - 第二层：目标图当前必须已处于回收站（防止绕过回收站直接物理误删活跃图），且**仅限所有者本人**（`ownerId == currentUserId`）。
- **请求体（二次确认校验，R8）**：
  ```json
  {
    "confirmation": "彻底删除"
  }
  ```
  - `confirmation`（`string`，必填）：须精确等于 `"彻底删除"`，不匹配时返回 `400 VALIDATION_ERROR`（「确认文字不匹配，请准确输入『彻底删除』。」），与前端二次确认弹窗双重保障 `R8`。
- **业务逻辑**：物理删除该流程图主记录、全部历史版本、协作者关联与历史分享链接记录，不可恢复。记录操作日志：`action = "彻底删除流程图"`，`target = diagram.title`。
- **成功响应**：`204 No Content`

---

## 9. 分享、协作与所有权模块（Sharing & Collaboration）

### 9.1 获取流程图的分享链接列表

- **接口**：`GET /api/v1/diagrams/{diagramId}/share-links`
- **需求对应**：`E5`、`R3`
- **认证与权限**：
  - 第一层：`diagram.share`
  - 第二层：图未移入回收站，且**仅限当前所有者本人**（`ownerId == currentUserId`）
- **成功响应（`200 OK`）**：按创建时间降序返回当前所有权周期内的分享链接及其实时状态与访问次数：
  ```json
  {
    "items": [
      {
        "id": "a7100000-0000-4000-8000-000000000001",
        "token": "sL9xK2pQ7mN4vR8wT1yZ6cB3fH5jD0gA",
        "mode": "latest",
        "fixedVersion": null,
        "status": "active",
        "visitCount": 7,
        "expiresAt": null,
        "revokedAt": null,
        "createdAt": "2026-12-12T02:00:00Z"
      },
      {
        "id": "a7100000-0000-4000-8000-000000000002",
        "token": "pM3nQ8rV1wX5zC9bF2hJ6kL0tY4uI7oE",
        "mode": "fixed",
        "fixedVersion": 2,
        "status": "active",
        "visitCount": 2,
        "expiresAt": "2026-12-19T10:00:00Z",
        "revokedAt": null,
        "createdAt": "2026-12-12T10:00:00Z"
      }
    ]
  }
  ```
  - `status` 计算口径：`revokedAt != null` 为 `"revoked"`；否则 `expiresAt != null && expiresAt <= UtcNow` 为 `"expired"`；其余为 `"active"`。

### 9.2 创建只读分享链接

- **接口**：`POST /api/v1/diagrams/{diagramId}/share-links`
- **需求对应**：`E1`、`R3`、`R3.1`、`AC-03`、`AC-04`
- **认证与权限**：
  - 第一层：`diagram.share`
  - 第二层：图未移入回收站、**仅限所有者本人**，且该图已至少保存过 1 个版本（`currentVersion >= 1`，否则返回 `400 DIAGRAM_NOT_SAVED`）。
- **请求体**：
  ```json
  {
    "mode": "fixed",
    "fixedVersion": 2,
    "expiresAt": "2026-12-20T02:00:00Z"
  }
  ```
  - `mode`（`string`，必填）：`"latest"`（查看最新版）或 `"fixed"`（查看固定版本）。
  - `fixedVersion`（`integer | null`，条件必填）：当 `mode == "fixed"` 时必填，且目标版本必须仍存在于当前保留的最近 20 版历史中（否则返回 `404 RESOURCE_NOT_FOUND`）；当 `mode == "latest"` 时传 `null`。
  - `expiresAt`（`string | null`，可选）：ISO 8601 到期时间；传 `null` 表示永久有效（不设期限）；若非空，必须严格晚于服务端当前时间 `UtcNow`（否则返回 `400 VALIDATION_ERROR`）。
- **业务逻辑（R3.1 共享副本复用机制）**：
  - 使用密码学安全随机数生成器（`RandomNumberGenerator`）生成至少 32 字符的唯一 URL 安全 `token`。
  - 若 `mode == "fixed"`：查询独立分享副本表 `ShareSnapshots` 是否已存在 `(diagramId, fixedVersion)` 的快照记录；若不存在则从版本历史原样复制该版 `xml` 与 `showGrid` 创建一份独立快照，若已存在则直接共用该快照引用（多条固定到同一版本的链接共用一份副本，且后续该版本从 20 版编辑历史淘汰时不影响此副本）。
  - 记录操作日志：`action = "创建分享链接"`，`target = diagram.title`。
- **成功响应（`201 Created`）**：返回新建的 `ShareLinkDto`。

### 9.3 撤销分享链接

- **接口**：`DELETE /api/v1/diagrams/{diagramId}/share-links/{linkId}`
- **需求对应**：`E1`、`R3`、`R3.1`
- **认证与权限**：
  - 第一层：`diagram.share`
  - 第二层：图未移入回收站，且**仅限所有者本人**
- **业务逻辑**：
  - 将目标链接的 `revokedAt` 设为 `UtcNow`（不影响同一张图的其他有效链接，`E1`）。
  - 若该链接为 `mode == "fixed"`，检查同一 `(diagramId, fixedVersion)` 分享副本是否还有其他处于 `"active"` 状态（未撤销且未过期）的分享链接引用；若已无任何有效引用，**立即物理清理该固定版分享副本**（`R3.1` / `AC-04`）。
  - 记录操作日志：`action = "撤销分享链接"`，`target = diagram.title`。
- **成功响应**：`204 No Content`

### 9.4 访客通过分享令牌匿名只读浏览

- **接口**：`GET /api/v1/shares/{token}`
- **需求对应**：`E2`、`E5`、`R1`、`R3`、`T7`、`N2`、`AC-03`、`AC-04`
- **认证与权限**：匿名公开端点（`[AllowAnonymous]`），**必须拒绝已登录账号（含普通用户与管理员）携带有效凭据访问（`403 PERMISSION_DENIED`），并按第 2.3 节完整执行 T7 五项令牌与状态校验**（裸放行不校验令牌属于课程直接判零项）。
- **计数与防缓存规则（E5 & R3）**：
  - 仅在五项校验全部通过且成功定位到图形内容后，将该条链接的 `visitCount` 原子加 `1`（同一浏览器刷新再次请求也加 `1`；无效、过期、已撤销请求以及个人工作台或协作者入口访问均不计入）。
  - 响应头必须包含 `Cache-Control: no-store, no-cache, must-revalidate` 与 `Pragma: no-cache`。
- **成功响应（`200 OK`）**：
  ```json
  {
    "title": "用户注册流程",
    "theme": "teal",
    "mode": "fixed",
    "versionNumber": 2,
    "readonlyLabel": "固定版本 v2",
    "showGrid": true,
    "xml": "<mxfile><diagram name=\"第 1 页\">...</diagram></mxfile>",
    "updatedAt": "2026-12-12T18:20:00Z"
  }
  ```
- **错误响应**：
  - `404 SHARE_LINK_INVALID`：令牌不存在、已过期、已撤销、图在回收站或链接因所有权转交失效（响应不含任何图数据）。
  - `403 PERMISSION_DENIED`：请求携带了有效登录凭据（须退出登录或使用未登录窗口查看），或管理员在角色权限矩阵中关闭了 `Guest` 的 `diagram.view_shared` 权限。

### 9.5 获取协作者清单

- **接口**：`GET /api/v1/diagrams/{diagramId}/collaborators`
- **需求对应**：`E5`、`R4`
- **认证与权限**：第一层 `diagram.share`；第二层图未移入回收站且**仅限所有者本人**
- **成功响应（`200 OK`）**：
  ```json
  {
    "items": [
      {
        "userId": "8b6e7f12-3c4a-4e89-9a1b-123456789002",
        "username": "chen",
        "name": "陈屿",
        "isActive": true,
        "accessLevel": "edit",
        "createdAt": "2026-12-11T06:00:00Z"
      },
      {
        "userId": "8b6e7f12-3c4a-4e89-9a1b-123456789003",
        "username": "zhou",
        "name": "周宁",
        "isActive": true,
        "accessLevel": "view",
        "createdAt": "2026-12-11T06:05:00Z"
      }
    ]
  }
  ```

### 9.6 添加协作者

- **接口**：`POST /api/v1/diagrams/{diagramId}/collaborators`
- **需求对应**：`E3`、`R4`
- **认证与权限**：第一层 `diagram.share`；第二层图未移入回收站且**仅限所有者本人**
- **请求体**：
  ```json
  {
    "userId": "8b6e7f12-3c4a-4e89-9a1b-123456789002",
    "accessLevel": "edit"
  }
  ```
  - `userId`（`string`，UUID，必填）：目标用户 ID。
  - `accessLevel`（`string`，必填）：`"view"`（仅查看）或 `"edit"`（可编辑）。
- **校验规则**：
  - `userId == ownerId` 返回 `400 SELF_OPERATION_FORBIDDEN`；
  - 目标用户不存在或已停用返回 `404` / `400`；
  - 目标用户持有 `Admin` 角色返回 `422 PERMISSION_NOT_ASSIGNABLE`（禁止通过协作授权使管理员获取查看他人图内容的入口）；
  - 已在协作者列表中返回 `409 DUPLICATE_RESOURCE`。
- **审计日志**：`action = "添加协作者"`，`target = "{diagram.title} · {targetUser.name}"`
- **成功响应（`201 Created`）**：返回新增的 `CollaboratorDto`。

### 9.7 调整协作者权限

- **接口**：`PATCH /api/v1/diagrams/{diagramId}/collaborators/{userId}`
- **需求对应**：`E3`、`R4`、`AC-05`
- **认证与权限**：第一层 `diagram.share`；第二层图未移入回收站且**仅限所有者本人**
- **请求体**：
  ```json
  {
    "accessLevel": "view"
  }
  ```
- **业务逻辑（R4 即时生效）**：更新后立即作用于目标账号的下一次请求；若某协作者已打开编辑器但在此期间被降级为 `"view"`，其随后的 `PUT .../content` 保存请求立即被第二层授权拦截（`403`）。
- **审计日志**：`action = "调整协作权限"`，`target = "{diagram.title} · {targetUser.name}"`
- **成功响应（`200 OK`）**：返回更新后的 `CollaboratorDto`。

### 9.8 移除协作者

- **接口**：`DELETE /api/v1/diagrams/{diagramId}/collaborators/{userId}`
- **需求对应**：`E3`、`R4`
- **认证与权限**：第一层 `diagram.share`；第二层图未移入回收站且**仅限所有者本人**
- **业务逻辑**：物理移除协作关系，被移除账号立即失去读取与保存权限。记录操作日志：`action = "移除协作者"`，`target = "{diagram.title} · {targetUser.name}"`。
- **成功响应**：`204 No Content`

### 9.9 转交流程图所有权

- **接口**：`POST /api/v1/diagrams/{diagramId}/transfer`
- **需求对应**：`E4`、`R5`、`AC-05`
- **认证与权限**：
  - 第一层：`diagram.transfer`
  - 第二层：图未移入回收站，且**仅限当前所有者本人**（`ownerId == currentUserId`）
- **请求体**：
  ```json
  {
    "newOwnerId": "8b6e7f12-3c4a-4e89-9a1b-123456789002"
  }
  ```
- **业务逻辑（R5 原子事务与接收方同名冲突校验）**：
  1. 校验接收账号 `newOwnerId` 存在、处于启用状态、持有 `User` 角色，且 `newOwnerId != currentOwnerId`。
  2. 校验接收方（`newOwnerId`）名下活跃流程图（`deletedAt == null`）中是否已存在与当前图同名的流程图（排除当前图自身）；若存在同名冲突，拒绝转交并返回 `409 DUPLICATE_RESOURCE`（`「接收方名下已存在同名流程图「{diagram.title}」，请先重命名后再转交。」`）。
  3. 将 `diagram.ownerId` 更新为 `newOwnerId`（`creatorId` 保持初始创建者不变），并将 `diagram.folderId` 置为 `null`（脱离原所有者的个人文件夹）。
  4. 调整协作者表：若 `newOwnerId` 原本在协作者列表中则将其移除；将原所有者加入协作者列表并设为 `accessLevel = "edit"`（注：若原所有者同时持有 `Admin` 角色，受第 2.2 节管理员内容隔离红线约束，其在持有 `Admin` 角色期间不得读取已归属他人的图形内容）。
  5. **立即将原所有者此前为该图创建的全部有效分享链接永久标记为已撤销**（`revokedAt = UtcNow`），并清理关联的全部固定版本分享副本（`R5`）。
  6. 记录操作日志：`action = "转交所有权"`，`target = "{diagram.title} → {newOwner.name}"`。
- **错误响应**：
  - `409 DUPLICATE_RESOURCE`：接收方名下已存在同名活跃流程图，须先重命名后再转交。
- **成功响应（`200 OK`）**：
  ```json
  {
    "diagramId": "d1000000-0000-4000-8000-000000000001",
    "previousOwnerId": "8b6e7f12-3c4a-4e89-9a1b-123456789001",
    "newOwner": {
      "id": "8b6e7f12-3c4a-4e89-9a1b-123456789002",
      "username": "chen",
      "name": "陈屿"
    },
    "transferredAt": "2026-12-13T02:20:00Z"
  }
  ```

---

## 10. 系统管理后台模块（Administration）

### 10.1 分页查询用户列表与统计摘要

- **接口**：`GET /api/v1/admin/users`
- **需求对应**：`A2`
- **认证与权限**：第一层要求 `admin.user_manage`
- **查询参数（Query）**：
  - `keyword`（`string`，可选）：匹配显示姓名或登录账号。
  - `status`（`string`，可选）：`"active"`（正常）或 `"inactive"`（已停用），缺省不限。
  - `role`（`string`，可选）：`"Admin"`（含系统管理员角色的账号）或 `"User"`（仅注册用户角色的普通账号），缺省不限。
  - `page`（`integer`，默认 `1`）、`pageSize`（`integer`，默认 `8`）。
- **成功响应（`200 OK`）**：同时返回顶部四张统计指标卡所需的全站汇总 `summary` 与当前分页列表 `items`：
  ```json
  {
    "summary": {
      "totalCount": 12,
      "activeCount": 10,
      "inactiveCount": 2,
      "adminCount": 1
    },
    "items": [
      {
        "id": "8b6e7f12-3c4a-4e89-9a1b-123456789001",
        "username": "lin",
        "name": "林晓",
        "roles": ["User"],
        "isActive": true,
        "createdAt": "2026-12-01T00:00:00Z",
        "updatedAt": "2026-12-01T00:00:00Z"
      }
    ],
    "total": 12,
    "page": 1,
    "pageSize": 8,
    "totalPages": 2
  }
  ```

### 10.2 新增系统用户

- **接口**：`POST /api/v1/admin/users`
- **需求对应**：`A2`、`T5`
- **认证与权限**：第一层要求 `admin.user_manage`
- **请求体**：
  ```json
  {
    "username": "liran",
    "name": "李然",
    "password": "InitialPassword123!",
    "roles": ["User"]
  }
  ```
  - `username`（`string`，必填）：正则 `^[a-z0-9_]{3,24}$`，统一转小写存储，全站唯一（重复返回 `409 DUPLICATE_RESOURCE`）。
  - `name`（`string`，必填）：显示姓名，`1–24` 字符。
  - `password`（`string`，必填）：初始登录密码，长度 `8–64` 位，服务端加盐哈希存储。
  - `roles`（`string[]`，可选）：缺省为 `["User"]`；若配置为管理员须同时包含 `["User", "Admin"]`（`2.1` / `A5`）。
- **审计日志**：`action = "新建账号"`，`target = "{name}（@{username}）"`（如 `"李然（@liran）"`）
- **成功响应（`201 Created`）**：返回新建的 `AdminUserDto`。

### 10.3 停用或启用用户账号

- **接口**：`PATCH /api/v1/admin/users/{userId}/status`
- **需求对应**：`A2`、`T5`
- **认证与权限**：第一层要求 `admin.user_manage`
- **请求体**：
  ```json
  {
    "isActive": false
  }
  ```
- **业务逻辑**：
  - 禁止管理员停用当前登录的本人账号（返回 `400 SELF_OPERATION_FORBIDDEN`）。
  - 当 `isActive` 置为 `false` 时，**立即吊销该账号的全部活跃登录令牌**，使其无法继续访问受保护接口或重新登录。
  - 记录操作日志：`action = "停用账号"` 或 `"启用账号"`，`target = "{targetUser.name}（@{targetUser.username}）"`（如 `"林晓（@lin）"`）。
- **成功响应（`200 OK`）**：返回更新后的 `AdminUserDto`。

### 10.4 重置用户登录密码

- **接口**：`PUT /api/v1/admin/users/{userId}/password`
- **需求对应**：`A2`、`T5`
- **认证与权限**：第一层要求 `admin.user_manage`
- **请求体**：
  ```json
  {
    "newPassword": "ResetPassword123!"
  }
  ```
  - `newPassword`（`string`，必填）：长度 `8–64` 位。
- **业务逻辑**：重新生成随机盐更新密码哈希，**立即吊销该用户全部活跃登录令牌**。记录操作日志：`action = "重置密码"`，`target = "{targetUser.name}（@{targetUser.username}）"`。
- **成功响应**：`204 No Content`

### 10.5 分配用户角色

- **接口**：`PUT /api/v1/admin/users/{userId}/roles`
- **需求对应**：`A5`、角色边界 `2.1`
- **认证与权限**：第一层要求 `admin.user_manage`
- **请求体**：
  ```json
  {
    "roles": ["User", "Admin"]
  }
  ```
- **校验规则**：
  - 仅允许传入 `["User"]` 或 `["User", "Admin"]`（`Guest` 为匿名访客身份，不得授予注册账号；管理员账号必须同时保留 `User` 基础角色）。
  - 禁止移除当前操作者本人的 `Admin` 角色（返回 `400 SELF_OPERATION_FORBIDDEN`），防止系统失去管理员。
  - 记录操作日志：`action = "授予角色"`，`target = "{targetUser.name}（@{targetUser.username}）"`。
- **成功响应（`200 OK`）**：返回更新后的 `AdminUserDto`。

### 10.6 获取内置角色与权限配置矩阵

- **接口**：`GET /api/v1/admin/roles`
- **需求对应**：`A3`、`A4`
- **认证与权限**：第一层要求 `admin.user_manage`
- **约束（A3）**：系统固定内置 `Guest`、`User`、`Admin` 三类角色，**不提供新增、删除或重命名角色的接口**。
- **成功响应（`200 OK`）**：
  ```json
  {
    "roles": [
      {
        "code": "Guest",
        "name": "访客",
        "description": "持有效分享链接的访问者",
        "isBuiltin": true,
        "enabledPermissions": ["diagram.view_shared"]
      },
      {
        "code": "User",
        "name": "注册用户",
        "description": "创建、管理个人流程图与参与协作",
        "isBuiltin": true,
        "enabledPermissions": [
          "diagram.create",
          "diagram.edit_own",
          "diagram.delete_own",
          "diagram.share",
          "diagram.transfer",
          "diagram.restore",
          "diagram.edit_shared"
        ]
      },
      {
        "code": "Admin",
        "name": "系统管理员",
        "description": "管理平台用户、角色权限、全站流程图信息与操作日志",
        "isBuiltin": true,
        "enabledPermissions": [
          "diagram.create",
          "diagram.edit_own",
          "diagram.delete_own",
          "admin.user_manage",
          "admin.metadata_view",
          "admin.log_view"
        ]
      }
    ],
    "permissionCatalog": [
      { "key": "diagram.view_shared", "name": "查看分享链接", "group": "分享访问", "assignableRoles": ["Guest"] },
      { "key": "diagram.create", "name": "新建流程图", "group": "流程图操作", "assignableRoles": ["User", "Admin"] },
      { "key": "diagram.edit_own", "name": "编辑个人流程图", "group": "流程图操作", "assignableRoles": ["User", "Admin"] },
      { "key": "diagram.delete_own", "name": "删除个人流程图", "group": "流程图操作", "assignableRoles": ["User", "Admin"] },
      { "key": "diagram.share", "name": "管理分享与协作者", "group": "流程图操作", "assignableRoles": ["User"] },
      { "key": "diagram.transfer", "name": "转交所有权", "group": "流程图操作", "assignableRoles": ["User"] },
      { "key": "diagram.restore", "name": "还原回收站流程图", "group": "流程图操作", "assignableRoles": ["User"] },
      { "key": "diagram.edit_shared", "name": "编辑协作流程图", "group": "流程图操作", "assignableRoles": ["User"] },
      { "key": "admin.user_manage", "name": "用户与角色权限管理", "group": "后台管理", "assignableRoles": ["Admin"] },
      { "key": "admin.metadata_view", "name": "查看全站流程图信息", "group": "后台管理", "assignableRoles": ["Admin"] },
      { "key": "admin.log_view", "name": "查看操作日志", "group": "后台管理", "assignableRoles": ["Admin"] }
    ]
  }
  ```

### 10.7 更新指定角色的启用权限集合

- **接口**：`PUT /api/v1/admin/roles/{roleCode}/permissions`
- **需求对应**：`A4`、`AC-01`
- **认证与权限**：第一层要求 `admin.user_manage`
- **路径参数**：`roleCode` 取值 `"Guest"`、`"User"` 或 `"Admin"`（其他值返回 `404 RESOURCE_NOT_FOUND`）。
- **请求体**：
  ```json
  {
    "enabledPermissions": [
      "diagram.create",
      "diagram.edit_own",
      "diagram.delete_own",
      "diagram.transfer",
      "diagram.restore",
      "diagram.edit_shared"
    ]
  }
  ```
- **核心校验规则（A4 矩阵留空禁授红线）**：
  - 遍历 `enabledPermissions` 中的每一项，核验其是否属于 `permissionCatalog` 中该 `roleCode` 的 `assignableRoles` 允许范围。
  - **一旦包含任何矩阵空白项**（例如尝试向 `User` 授予 `"admin.user_manage"`，或向 `Admin` 授予 `"diagram.share"`），立即拒绝整次请求并返回 `422 PERMISSION_NOT_ASSIGNABLE`（「该角色不支持分配此项功能权限（`admin.user_manage`）。」）。
  - 为防止管理员自锁后台，`roleCode == "Admin"` 时建议保留 `"admin.user_manage"` 不可关闭（否则返回 `400 SELF_OPERATION_FORBIDDEN`）。
  - 变更落库后**立即对持有该角色的全部账号生效**；双角色管理员仍可通过另一角色当前已启用的同名权限执行本人图操作（`AC-01`）。
  - 对比变更前后差异，逐项写入操作日志：`action = "启用角色权限"` 或 `"停用角色权限"`，`target = "{角色中文名} · {权限中文名}"`。
- **成功响应（`200 OK`）**：
  ```json
  {
    "code": "User",
    "enabledPermissions": [
      "diagram.create",
      "diagram.edit_own",
      "diagram.delete_own",
      "diagram.transfer",
      "diagram.restore",
      "diagram.edit_shared"
    ]
  }
  ```

### 10.8 分页查询全站图文档元数据

- **接口**：`GET /api/v1/admin/diagrams`
- **需求对应**：角色边界 `2.1`、`N1`、`P1`、`AC-01`
- **认证与权限**：第一层要求 `admin.metadata_view`
- **内容物理隔离红线（N1 & P1）**：本接口对应的 C# 响应 DTO 类型定义中**严禁包含 `xml`、`thumbnail`、图形节点结构、分享令牌 `token` 等任何绘制内容或预览字段**；服务端 SQL/ORM 投影查询（`Select`）只允许读取元数据列，不读取大字段列。
- **查询参数（Query）**：
  - `keyword`（`string`，可选）：按图文档标题或创建者姓名/账号模糊匹配。
  - `status`（`string`，可选）：`"active"`（正常）或 `"recycled"`（回收站），缺省返回全部未彻底清理的记录。
  - `page`（`integer`，默认 `1`）、`pageSize`（`integer`，默认 `8`）。
- **成功响应（`200 OK`）**：按 `updatedAt` 降序排列：
  ```json
  {
    "items": [
      {
        "id": "d1000000-0000-4000-8000-000000000001",
        "title": "用户注册流程",
        "creatorName": "林晓",
        "creatorUsername": "lin",
        "status": "active",
        "sizeBytes": 4820,
        "createdAt": "2026-12-10T02:00:00Z",
        "updatedAt": "2026-12-13T00:50:00Z"
      }
    ],
    "total": 16,
    "page": 1,
    "pageSize": 8,
    "totalPages": 2
  }
  ```

### 10.9 分页查询操作日志

- **接口**：`GET /api/v1/admin/audit-logs`
- **需求对应**：`A6`
- **认证与权限**：第一层要求 `admin.log_view`
- **查询参数（Query）**：
  - `operator`（`string`，可选）：按操作人显示姓名或登录账号模糊匹配。
  - `target`（`string`，可选）：按操作对象摘要（图标题、`姓名（@账号）` 格式的目标用户、文件夹名、角色权限名）**或操作行为关键词（`action`，如 `"修改密码"`、`"重置密码"`）**大小写不敏感模糊匹配（前端保留「操作人、操作对象、起止日期」四项筛选栏，不增加操作行为下拉框，可直接在此字段按姓名、账号或行为名称检索）。
  - `action`（`string`，可选）：按操作行为精确筛选（如 `"保存流程图"`、`"停用账号"`；保留该可选查询参数供接口兼容）。
  - `from`（`string`，可选）：起始日期 `YYYY-MM-DD`（含当日 `00:00:00`）。
  - `to`（`string`，可选）：结束日期 `YYYY-MM-DD`（含当日 `23:59:59`；早于 `from` 返回 `400 VALIDATION_ERROR`）。
  - `page`（`integer`，默认 `1`）、`pageSize`（`integer`，默认 `8`，前端管理后台操作日志页传 `15`）。
- **成功响应（`200 OK`）**：按 `createdAt` 降序（同时间戳按 `id` 降序确定性排序）排列：
  ```json
  {
    "items": [
      {
        "id": "c9000000-0000-4000-8000-000000000001",
        "operatorId": "8b6e7f12-3c4a-4e89-9a1b-123456789001",
        "operatorName": "林晓",
        "operatorUsername": "lin",
        "action": "保存流程图",
        "target": "用户注册流程",
        "createdAt": "2026-12-13T00:50:00Z"
      }
    ],
    "total": 11,
    "page": 1,
    "pageSize": 8,
    "totalPages": 2
  }
  ```

---

## 11. 核心数据结构字典（DTO Schemas）

### 11.1 枚举取值约定

| 枚举语义 | 允许取值 | 说明 |
| --- | --- | --- |
| 内置角色 `RoleCode` | `"Guest"` \| `"User"` \| `"Admin"` | 固定三类，严禁增删或改名（`A3`） |
| 图访问级别 `AccessLevel` | `"owner"` \| `"edit"` \| `"view"` | 针对单张图的资源关系 |
| 协作授权级别 `CollaboratorAccess` | `"edit"` \| `"view"` | 协作者仅可授予查看或编辑之一（`R4`） |
| 分享查看模式 `ShareMode` | `"latest"` \| `"fixed"` | 最新版跟随保存更新；固定版读取独立快照（`R3.1`） |
| 分享链接状态 `ShareLinkStatus` | `"active"` \| `"expired"` \| `"revoked"` | 有效 / 已过期 / 已撤销 |
| 主题色标 `ThemeColor` | `"teal"` \| `"cobalt"` \| `"amber"` \| `"terracotta"` \| `"indigo"` \| `"slate"` | 文件夹与流程图视觉色标 |

### 11.2 标准审计动作字典（`AuditLog.action`）

为保证 `A6` 操作日志检索口径一致并与前端警示色标规则（含「停用 / 删除 / 撤销 / 转交」高亮）对齐，服务端写入审计日志统一采用下列标准中文动作名：

| 业务域 | 标准 `action` 取值 | `target` 记录格式约定 |
| --- | --- | --- |
| 账号与认证 | `"登录系统"`、`"修改密码"` | `"{姓名}（@{账号}）"`（如 `"林晓（@lin）"`） |
| 用户与角色管理 | `"新建账号"`、`"停用账号"`、`"启用账号"`、`"重置密码"`、`"授予角色"` | `"{目标用户姓名}（@{目标用户账号}）"`（如 `"李铁柱（@zhu）"`） |
| 角色权限矩阵 | `"启用角色权限"`、`"停用角色权限"` | `"{角色中文名} · {权限中文名}"` |
| 文件夹管理 | `"新建文件夹"`、`"重命名文件夹"`、`"删除文件夹"` | 文件夹名称 |
| 图文档与版本 | `"新建流程图"`、`"导入流程图"`、`"保存流程图"`、`"重命名流程图"`、`"移动流程图"`、`"复制流程图"`、`"回滚流程图"` | 流程图标题 |
| 回收站 | `"移入回收站"`、`"还原流程图"`、`"彻底删除流程图"` | 流程图标题 |
| 分享、协作与转交 | `"创建分享链接"`、`"撤销分享链接"`、`"添加协作者"`、`"调整协作权限"`、`"移除协作者"`、`"转交所有权"` | 流程图标题（协作者含 `" · {用户名}"`，转交含 `" → {新所有者姓名}"`） |

### 11.3 字段校验约束汇总

| 实体与字段 | 类型 | 必填 | 校验规则 |
| --- | --- | --- | --- |
| `User.username` | `string` | 是 | `3–24` 位小写英文字母、数字或下划线（`^[a-z0-9_]{3,24}$`），全站唯一 |
| `User.name` | `string` | 是 | 去除首尾空白后 `1–24` 字符 |
| `User.password` | `string` | 是 | `8–64` 字符，服务端仅存加盐慢哈希 |
| `Folder.name` | `string` | 是 | 去除首尾空白后 `1–60` 字符，同一 `ownerId` 下唯一 |
| `Diagram.title` | `string` | 是 | 去除首尾空白后 `1–100` 字符，同一 `ownerId` 名下活跃图（`deletedAt == null`）唯一 |
| `Diagram.xml` | `string` | 保存/导入必填 | `1 B – 5,242,880 B`（5 MB）合法 UTF-8 文本，原样存储与回传（`R10`、`T4`） |
| `Diagram.thumbnail` | `string \| null` | 否 | 浏览器生成的 `data:image/svg+xml` 或 `data:image/png` 字符串，`<= 256 KB` |
| `ShareLink.token` | `string` | 系统生成 | `>= 32` 位密码学随机 Base64Url 字符串，全局唯一索引 |
| `ShareLink.expiresAt` | `string \| null` | 否 | `null` 或晚于当前 UTC 时间的 ISO 8601 时间戳 |
