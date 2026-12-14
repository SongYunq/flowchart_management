import { api } from "./api.js";
import { hasPermission, roleCatalog } from "./store.js";
import { escapeHtml as html, formatBytes, icon, openModal, passwordInput, timestamp } from "./ui.js";

const roleNames = { Guest: "访客", User: "注册用户", Admin: "系统管理员" };
const pageSize = 8;

const sections = {
  accounts: {
    title: "用户管理",
    description: "检索、新增与维护系统账号状态，分配角色与重置密码。",
    permission: "admin.user_manage",
  },
  roles: {
    title: "角色与权限矩阵",
    description: "固定内置 Guest、User、Admin 三类角色，不可增删改名；权限开关即时作用于持有对应角色的账号。",
    permission: "admin.user_manage",
  },
  metadata: {
    title: "全站图文档元数据",
    description: "仅展示全站图文档的标题、创建者、体积与时间元数据，严禁查阅、预览或导出任何图形内容。",
    permission: "admin.metadata_view",
  },
  logs: {
    title: "操作日志",
    description: "按操作人、操作对象与时间范围查询平台业务及管理审计记录。",
    permission: "admin.log_view",
  },
};

function renderPagination(total, page, totalPages) {
  const pages = Math.max(1, totalPages || Math.ceil(total / pageSize));
  const safe = Math.min(Math.max(1, page), pages);
  return `<nav class="pagination" aria-label="分页导航">
    <span class="num">共 ${total} 条 · 第 ${safe} / ${pages} 页</span>
    <div class="pagination-controls">
      <button type="button" class="page-btn" data-admin-page="${safe - 1}" aria-label="上一页" ${safe <= 1 ? "disabled" : ""}>${icon("left", 14)}</button>
      ${Array.from({ length: pages }, (_, idx) => {
        const n = idx + 1;
        return `<button type="button" class="page-btn" data-admin-page="${n}" ${n === safe ? 'aria-current="page"' : ""}>${n}</button>`;
      }).join("")}
      <button type="button" class="page-btn" data-admin-page="${safe + 1}" aria-label="下一页" ${safe >= pages ? "disabled" : ""}>${icon("chevron", 14)}</button>
    </div>
  </nav>`;
}

function emptyTable(title) {
  return `<div class="empty-state empty-state--flat">
    <span class="empty-orb">${icon("search", 20)}</span>
    <h3>${html(title)}</h3>
    <p>可尝试更换关键词或清除当前筛选条件。</p>
  </div>`;
}

export function mountAdmin(root, { section, account, navigate, toast, refreshAccount, syncSidebar }) {
  const activeSection = sections[section] ? section : "accounts";
  const config = sections[activeSection];
  let page = 1;
  let filters = {};
  let currentUsers = [];
  let currentRolesMatrix = null;
  let disposed = false;

  function accountsView(data) {
    const summary = data.summary || { totalCount: 0, activeCount: 0, inactiveCount: 0, adminCount: 0 };
    const shown = data.items || [];
    currentUsers = shown;

    return `<div class="metric-grid">
        <div class="metric-card"><small>全部账号</small><strong>${summary.totalCount}</strong></div>
        <div class="metric-card"><small>正常使用</small><strong style="color:var(--good);">${summary.activeCount}</strong></div>
        <div class="metric-card"><small>已停用</small><strong style="color:var(--ink-muted);">${summary.inactiveCount}</strong></div>
        <div class="metric-card"><small>系统管理员</small><strong style="color:var(--accent-ink);">${summary.adminCount}</strong></div>
      </div>
      <div class="surface">
        <form class="filter-bar filter-bar--flush" data-admin-filter novalidate>
          <label class="field field--wide">
            <span class="field-label">搜索用户</span>
            <input class="input" type="search" name="query" value="${html(filters.query)}" placeholder="输入姓名或登录账号">
          </label>
          <label class="field">
            <span class="field-label">账号状态</span>
            <select class="select" name="status">
              <option value="">全部状态</option>
              <option value="active" ${filters.status === "active" ? "selected" : ""}>正常</option>
              <option value="inactive" ${filters.status === "inactive" ? "selected" : ""}>已停用</option>
            </select>
          </label>
          <label class="field">
            <span class="field-label">角色筛选</span>
            <select class="select" name="role">
              <option value="">全部角色</option>
              <option value="Admin" ${filters.role === "Admin" ? "selected" : ""}>含系统管理员</option>
              <option value="User" ${filters.role === "User" ? "selected" : ""}>仅注册用户</option>
            </select>
          </label>
          <div class="filter-bar-actions">
            <button type="submit" class="btn btn-primary">查询</button>
            <button type="button" class="btn btn-secondary" data-clear-filters>重置</button>
          </div>
          <p class="form-error filter-bar-error" role="alert" hidden></p>
        </form>
        ${
          shown.length
            ? `<div class="table-scroll"><table class="data-table">
                <thead><tr>
                  <th scope="col" style="width:28%;">用户</th>
                  <th scope="col" style="width:24%;">角色</th>
                  <th scope="col" style="width:14%;">状态</th>
                  <th scope="col" class="col-right" style="width:34%;">管理操作</th>
                </tr></thead>
                <tbody>${shown
                  .map((u, idx) => {
                    const tone = ((data.page - 1) * pageSize + idx) % 4;
                    const isSelf = u.id === account.id;
                    return `<tr>
                      <td>
                        <div class="person-cell">
                          <span class="avatar${u.roles.includes("Admin") ? " avatar--obsidian" : ""}" data-tone="${tone}">${html(u.name.slice(0, 1))}</span>
                          <div>
                            <div class="cell-title">${html(u.name)}</div>
                            <div class="cell-sub mono">@${html(u.username)}</div>
                          </div>
                        </div>
                      </td>
                      <td>${u.roles
                        .map(
                          (r) =>
                            `<span class="badge ${r === "Admin" ? "badge--obsidian" : ""}" style="margin-right:4px;">${html(roleNames[r] || r)}</span>`,
                        )
                        .join("")}</td>
                      <td><span class="badge badge-dot ${u.isActive ? "badge--good" : ""}">${u.isActive ? "正常" : "已停用"}</span></td>
                      <td class="col-right">
                        <div class="row-actions">
                          <button type="button" class="btn btn-ghost btn-sm" data-row-action="roles" data-account-id="${html(u.id)}">分配角色</button>
                          <button type="button" class="btn btn-ghost btn-sm" data-row-action="reset" data-account-id="${html(u.id)}">重置密码</button>
                          <button type="button" class="btn ${u.isActive ? "btn-danger-ghost" : "btn-secondary"} btn-sm" data-row-action="status" data-account-id="${html(u.id)}" ${isSelf && u.isActive ? 'disabled title="不能停用当前登录管理员自身"' : ""}>${u.isActive ? "停用" : "启用"}</button>
                        </div>
                      </td>
                    </tr>`;
                  })
                  .join("")}</tbody>
              </table></div>`
            : emptyTable("没有找到匹配的用户账号")
        }
        ${renderPagination(data.total, data.page, data.totalPages)}
      </div>`;
  }

  function rolesView(matrix) {
    currentRolesMatrix = matrix;
    const catalog = matrix.permissionCatalog || [];
    const roleMap = new Map((matrix.roles || []).map((r) => [r.code, r]));
    const groups = [...new Set(catalog.map((p) => p.group))];

    const rowsHtml = groups
      .map((group) => {
        const items = catalog.filter((p) => p.group === group);
        return (
          `<tr class="role-group-row"><td colspan="4">${html(group)}</td></tr>` +
          items
            .map((perm) => {
              const cols = roleCatalog
                .map(({ key: roleCode }) => {
                  if (!perm.assignableRoles.includes(roleCode)) {
                    return `<td class="col-center"><span class="perm-absent" aria-label="不可分配">—</span></td>`;
                  }
                  const enabledList = roleMap.get(roleCode)?.enabledPermissions || [];
                  const checked = enabledList.includes(perm.key);
                  const lockedSelf = roleCode === "Admin" && perm.key === "admin.user_manage";
                  return `<td class="col-center">
                    <button type="button" class="switch" role="switch" aria-checked="${checked}"
                      aria-label="${roleNames[roleCode]} · ${html(perm.name)}"
                      data-perm-role="${roleCode}" data-perm-key="${html(perm.key)}"
                      ${lockedSelf ? 'disabled title="保留后台管理权限以防止管理员自锁"' : ""}></button>
                  </td>`;
                })
                .join("");
              return `<tr>
                <td>
                  <div class="cell-title">${html(perm.name)}</div>
                  <div class="cell-sub mono">${html(perm.key)}</div>
                </td>
                ${cols}
              </tr>`;
            })
            .join("")
        );
      })
      .join("");

    return `<div class="callout callout--accent" style="margin-bottom:18px;">
        ${icon("shield", 16)}
        <span><strong>RBAC0 安全边界：</strong>内置 Guest、User、Admin 三类角色不可增删改名；仅可开关矩阵中的允许配置项，标示「—」的留空项不可跨角色授予。</span>
      </div>
      <div class="surface">
        <div class="table-scroll"><table class="data-table role-table">
          <thead><tr>
            <th scope="col">权限点与标识</th>
            ${roleCatalog
              .map(
                (r) =>
                  `<th scope="col" class="col-center">${html(r.label)} <span class="mono" style="font-weight:400;opacity:.68;">${r.key}</span></th>`,
              )
              .join("")}
          </tr></thead>
          <tbody>${rowsHtml}</tbody>
        </table></div>
      </div>`;
  }

  function metadataView(data) {
    const shown = data.items || [];
    return `<div class="callout" style="margin-bottom:18px;">
        ${icon("lock", 16)}
        <span><strong>内容隔离规范：</strong>本视图仅展示全站元数据，服务端接口物理隔离图形 XML 与预览缩略图，不提供任何内容读取或导出入口。</span>
      </div>
      <div class="surface">
        <form class="filter-bar filter-bar--flush" data-admin-filter novalidate>
          <label class="field field--wide">
            <span class="field-label">检索图文档</span>
            <input class="input" type="search" name="query" value="${html(filters.query)}" placeholder="输入标题或创建者姓名">
          </label>
          <label class="field">
            <span class="field-label">文档状态</span>
            <select class="select" name="status">
              <option value="">全部状态</option>
              <option value="active" ${filters.status === "active" ? "selected" : ""}>正常</option>
              <option value="recycled" ${filters.status === "recycled" ? "selected" : ""}>回收站</option>
            </select>
          </label>
          <div class="filter-bar-actions">
            <button type="submit" class="btn btn-primary">查询</button>
            <button type="button" class="btn btn-secondary" data-clear-filters>重置</button>
          </div>
          <p class="form-error filter-bar-error" role="alert" hidden></p>
        </form>
        ${
          shown.length
            ? `<div class="table-scroll"><table class="data-table">
                <thead><tr>
                  <th scope="col" style="width:32%;">图文档标题</th>
                  <th scope="col" style="width:14%;">创建者</th>
                  <th scope="col" style="width:12%;">状态</th>
                  <th scope="col" style="width:12%;">大小</th>
                  <th scope="col" style="width:15%;">创建时间</th>
                  <th scope="col" style="width:15%;">更新时间</th>
                </tr></thead>
                <tbody>${shown
                  .map(
                    (d) => `<tr>
                      <td class="cell-title">${html(d.title)}</td>
                      <td class="cell-nowrap">${html(d.creatorName)}</td>
                      <td class="cell-nowrap"><span class="badge badge-dot ${d.status === "recycled" ? "badge--warn" : "badge--good"}">${d.status === "recycled" ? "回收站" : "正常"}</span></td>
                      <td class="cell-nowrap mono" style="font-size:12px;">${formatBytes(d.sizeBytes)}</td>
                      <td class="cell-nowrap mono" style="font-size:12px;color:var(--ink-muted);">${timestamp(d.createdAt)}</td>
                      <td class="cell-nowrap mono" style="font-size:12px;color:var(--ink-muted);">${timestamp(d.updatedAt)}</td>
                    </tr>`,
                  )
                  .join("")}</tbody>
              </table></div>`
            : emptyTable("没有匹配的图文档元数据")
        }
        ${renderPagination(data.total, data.page, data.totalPages)}
      </div>`;
  }

  function logsView(data) {
    const shown = data.items || [];
    return `<div class="surface">
      <form class="filter-bar filter-bar--flush" data-admin-filter novalidate>
        <label class="field">
          <span class="field-label">操作人</span>
          <input class="input" type="search" name="operator" value="${html(filters.operator)}" placeholder="姓名或账号">
        </label>
        <label class="field">
          <span class="field-label">操作对象</span>
          <input class="input" type="search" name="target" value="${html(filters.target)}" placeholder="图名称或账号">
        </label>
        <label class="field">
          <span class="field-label">起始日期</span>
          <input class="input" type="date" name="from" value="${html(filters.from)}">
        </label>
        <label class="field">
          <span class="field-label">结束日期</span>
          <input class="input" type="date" name="to" value="${html(filters.to)}">
        </label>
        <div class="filter-bar-actions">
          <button type="submit" class="btn btn-primary">查询</button>
          <button type="button" class="btn btn-secondary" data-clear-filters>重置</button>
        </div>
        <p class="form-error filter-bar-error" role="alert" hidden></p>
      </form>
      ${
        shown.length
          ? `<div class="table-scroll"><table class="data-table">
              <thead><tr>
                <th scope="col" style="width:18%;">发生时间</th>
                <th scope="col" style="width:18%;">操作人</th>
                <th scope="col" style="width:20%;">操作行为</th>
                <th scope="col" style="width:44%;">操作对象</th>
              </tr></thead>
              <tbody>${shown
                .map((e) => {
                  const isWarn = /停用|删除|撤销|转交/.test(e.action);
                  return `<tr>
                    <td class="cell-nowrap mono" style="font-size:12px;color:var(--ink-muted);">${timestamp(e.createdAt)}</td>
                    <td>
                      <div class="cell-title">${html(e.operatorName)}</div>
                      ${e.operatorUsername ? `<div class="cell-sub mono">@${html(e.operatorUsername)}</div>` : ""}
                    </td>
                    <td class="cell-nowrap"><span class="badge badge-dot ${isWarn ? "badge--warn" : "badge--accent"}">${html(e.action)}</span></td>
                    <td>${html(e.target)}</td>
                  </tr>`;
                })
                .join("")}</tbody>
            </table></div>`
          : emptyTable("没有匹配的操作日志记录")
      }
      ${renderPagination(data.total, data.page, data.totalPages)}
    </div>`;
  }

  async function draw() {
    if (!hasPermission(account, config.permission)) {
      root.innerHTML = `<div class="empty-state">
        <span class="empty-orb">${icon("shield", 22)}</span>
        <h3>无法访问「${html(config.title)}」</h3>
        <p>当前账号不具备访问此管理模块所需的权限点。</p>
        <button type="button" class="btn btn-primary" data-admin-back>返回个人工作台</button>
      </div>`;
      return;
    }

    try {
      let bodyHtml = "";
      if (activeSection === "accounts") {
        let res = await api.adminListUsers({
          keyword: filters.query,
          status: filters.status,
          role: filters.role,
          page,
          pageSize,
        });
        if (res.total > 0 && res.page > res.totalPages) {
          page = res.totalPages;
          res = await api.adminListUsers({
            keyword: filters.query,
            status: filters.status,
            role: filters.role,
            page,
            pageSize,
          });
        }
        if (disposed) return;
        page = Math.min(Math.max(1, res.page || 1), Math.max(1, res.totalPages || 1));
        bodyHtml = accountsView(res);
      } else if (activeSection === "roles") {
        const res = await api.adminGetRolesMatrix();
        if (disposed) return;
        bodyHtml = rolesView(res);
      } else if (activeSection === "metadata") {
        let res = await api.adminListDiagrams({
          keyword: filters.query,
          status: filters.status,
          page,
          pageSize,
        });
        if (res.total > 0 && res.page > res.totalPages) {
          page = res.totalPages;
          res = await api.adminListDiagrams({
            keyword: filters.query,
            status: filters.status,
            page,
            pageSize,
          });
        }
        if (disposed) return;
        page = Math.min(Math.max(1, res.page || 1), Math.max(1, res.totalPages || 1));
        bodyHtml = metadataView(res);
      } else if (activeSection === "logs") {
        let res = await api.adminListAuditLogs({
          operator: filters.operator,
          target: filters.target,
          from: filters.from,
          to: filters.to,
          page,
          pageSize,
        });
        if (res.total > 0 && res.page > res.totalPages) {
          page = res.totalPages;
          res = await api.adminListAuditLogs({
            operator: filters.operator,
            target: filters.target,
            from: filters.from,
            to: filters.to,
            page,
            pageSize,
          });
        }
        if (disposed) return;
        page = Math.min(Math.max(1, res.page || 1), Math.max(1, res.totalPages || 1));
        bodyHtml = logsView(res);
      }

      root.innerHTML = `<header class="page-head">
          <div>
            <h1>${html(config.title)}</h1>
            <p>${html(config.description)}</p>
          </div>
          <div class="page-head-actions">
            ${
              activeSection === "accounts"
                ? `<button type="button" class="btn btn-primary" data-admin-add>${icon("plus", 15)}<span>新增用户</span></button>`
                : ""
            }
          </div>
        </header>
        ${bodyHtml}`;
    } catch (error) {
      if (!disposed) {
        toast(error.message);
      }
    }
  }

  function openAddAccount() {
    openModal({
      title: "新增系统用户",
      subtitle: "创建平台账号，密码采用 PBKDF2 加盐慢哈希存储。",
      body: `<label class="field">
          <span class="field-label">显示姓名</span>
          <input class="input" name="name" required maxlength="24" autofocus placeholder="例如：李然">
        </label>
        <label class="field">
          <span class="field-label">登录账号</span>
          <input class="input mono" name="username" required minlength="3" maxlength="24" placeholder="3–24 位小写字母、数字或下划线">
        </label>
        <label class="field">
          <span class="field-label">初始登录密码</span>
          ${passwordInput({
            name: "password",
            value: "User1234!",
            autocomplete: "new-password",
            minlength: 8,
            maxlength: 64,
            placeholder: "8 至 64 位字符",
          })}
          <span class="field-hint">默认预填 User1234!，也可自行设定 8 位以上初始密码。</span>
        </label>
        <label class="check-line">
          <input type="checkbox" name="isAdmin">
          <span>同时授予系统管理员（Admin）角色</span>
        </label>`,
      submitLabel: "创建账号",
      async onSubmit(fields, _node, form) {
        const name = String(fields.get("name") ?? "").trim();
        const username = String(fields.get("username") ?? "").trim().toLowerCase();
        const password = String(fields.get("password") ?? "");
        const roles = fields.has("isAdmin") ? ["User", "Admin"] : ["User"];

        if (!name) {
          form.elements.name?.setAttribute("aria-invalid", "true");
          throw new Error("请输入显示姓名。");
        }
        if (!/^[a-z0-9_]{3,24}$/.test(username)) {
          form.elements.username?.setAttribute("aria-invalid", "true");
          throw new Error("登录账号须为 3 至 24 位小写英文字母、数字或下划线。");
        }
        if (password.length < 8 || password.length > 64) {
          form.elements.password?.setAttribute("aria-invalid", "true");
          throw new Error("初始密码长度须在 8 至 64 位之间。");
        }

        await api.adminCreateUser({ username, name, password, roles });
        filters = {};
        page = 1;
        await draw();
        toast(`账号 @${username} 已创建`);
      },
    });
  }

  function handleRowAction(action, id) {
    const user = currentUsers.find((u) => u.id === id);
    if (!user) {
      toast("该用户账号已不存在，正在刷新列表");
      draw();
      return;
    }

    if (action === "roles") {
      const isSelfAdmin = user.id === account.id && user.roles.includes("Admin");
      openModal({
        title: "分配用户角色",
        subtitle: `${user.name}（@${user.username}）`,
        body: `<label class="check-line"><input type="checkbox" checked disabled><span>注册用户（User）· 基础必选角色</span></label>
          <label class="check-line"><input type="checkbox" name="admin" ${user.roles.includes("Admin") ? "checked" : ""} ${isSelfAdmin ? "disabled" : ""}><span>系统管理员（Admin）· 拥有后台管理权限</span></label>
          <p class="field-hint">具备双角色的管理员可在工作台管理自己的图，但不可查阅他人图内容。</p>`,
        submitLabel: "保存角色",
        async onSubmit(fields) {
          const roles = isSelfAdmin || fields.has("admin") ? ["User", "Admin"] : ["User"];
          await api.adminAssignRoles(user.id, roles);
          const refreshed = await refreshAccount?.();
          if (refreshed) account = refreshed;
          syncSidebar?.();
          await draw();
          toast("用户角色分配已更新");
        },
      });
    }

    if (action === "status") {
      const nextActive = !user.isActive;
      const nextLabel = nextActive ? "启用账号" : "停用账号";
      openModal({
        title: nextLabel,
        subtitle: `${user.name}（@${user.username}）`,
        body: `<div class="callout ${nextActive ? "callout--accent" : "callout--warn"}">
          ${icon(nextActive ? "info" : "warn", 16)}
          <span>${nextActive ? "重新启用后，该账号可立即恢复登录。" : "停用后该账号的现有登录令牌将立即全部失效，且无法重新登录。"}</span>
        </div>`,
        submitLabel: nextLabel,
        danger: !nextActive,
        async onSubmit() {
          await api.adminUpdateUserStatus(user.id, nextActive);
          await draw();
          toast(`${nextLabel}已完成`);
        },
      });
    }

    if (action === "reset") {
      openModal({
        title: "重置用户密码",
        subtitle: `${user.name}（@${user.username}）`,
        body: `<label class="field">
            <span class="field-label">新密码</span>
            ${passwordInput({
              name: "newPassword",
              value: "User1234!",
              autocomplete: "new-password",
              minlength: 8,
              maxlength: 64,
              autofocus: true,
              placeholder: "8 至 64 位字符",
            })}
            <span class="field-hint">默认预填 User1234!，重置后该账号原有密码与活跃会话将立即失效。</span>
          </label>`,
        submitLabel: "确认重置",
        async onSubmit(fields, _node, form) {
          const pw = String(fields.get("newPassword") ?? "");
          if (pw.length < 8 || pw.length > 64) {
            form.elements.newPassword?.setAttribute("aria-invalid", "true");
            throw new Error("新密码长度须在 8 至 64 位之间。");
          }
          await api.adminResetPassword(user.id, pw);
          await draw();
          toast("用户密码已重置");
        },
      });
    }
  }

  function onSubmit(event) {
    const form = event.target.closest("[data-admin-filter]");
    if (!form) return;
    event.preventDefault();
    const next = Object.fromEntries(new FormData(form));
    const errBox = form.querySelector(".filter-bar-error");
    if (next.from && next.to && next.from > next.to) {
      errBox.textContent = "结束日期不能早于起始日期，请重新选择。";
      errBox.hidden = false;
      form.elements.to?.setAttribute("aria-invalid", "true");
      return;
    }
    errBox.hidden = true;
    filters = next;
    page = 1;
    draw();
  }

  async function onClick(event) {
    const btn = event.target.closest("button");
    if (!btn || !root.contains(btn) || btn.disabled) return;

    if (btn.hasAttribute("data-admin-back")) {
      navigate("mine");
      return;
    }
    if (btn.hasAttribute("data-admin-add")) {
      openAddAccount();
      return;
    }
    if (btn.hasAttribute("data-clear-filters")) {
      filters = {};
      page = 1;
      await draw();
      return;
    }
    if (btn.dataset.adminPage) {
      page = Number(btn.dataset.adminPage);
      await draw();
      return;
    }
    if (btn.dataset.rowAction) {
      handleRowAction(btn.dataset.rowAction, btn.dataset.accountId);
      return;
    }

    const { permRole, permKey } = btn.dataset;
    if (permRole && permKey && currentRolesMatrix) {
      const roleObj = currentRolesMatrix.roles.find((r) => r.code === permRole);
      if (!roleObj) return;
      const currentlyEnabled = roleObj.enabledPermissions.includes(permKey);
      const nextPermissions = currentlyEnabled
        ? roleObj.enabledPermissions.filter((k) => k !== permKey)
        : [...roleObj.enabledPermissions, permKey];

      btn.disabled = true;
      try {
        await api.adminUpdateRolePermissions(permRole, nextPermissions);
        const refreshed = await refreshAccount?.();
        if (refreshed) account = refreshed;
        syncSidebar?.();
        await draw();
        toast(`已${currentlyEnabled ? "停用" : "启用"} ${roleNames[permRole]} 的对应权限`);
      } catch (e) {
        btn.disabled = false;
        toast(e.message);
      }
    }
  }

  function onInput(event) {
    const form = event.target.closest?.("[data-admin-filter]");
    if (!form) return;
    event.target.removeAttribute("aria-invalid");
    const errBox = form.querySelector(".filter-bar-error");
    if (errBox) {
      errBox.hidden = true;
      errBox.textContent = "";
    }
  }

  root.addEventListener("submit", onSubmit);
  root.addEventListener("click", onClick);
  root.addEventListener("input", onInput);
  root.addEventListener("change", onInput);
  draw();

  return () => {
    disposed = true;
    root.removeEventListener("submit", onSubmit);
    root.removeEventListener("click", onClick);
    root.removeEventListener("input", onInput);
    root.removeEventListener("change", onInput);
  };
}
