import {
  hasPermission,
  logAction,
  newId,
  permissionCatalog,
  readState,
  roleCatalog,
  updateState,
} from "./store.js";
import { escapeHtml as html, formatBytes, icon, openModal, timestamp } from "./ui.js";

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

function matches(query, ...values) {
  const term = String(query ?? "").trim().toLowerCase();
  if (!term) return true;
  return values.some((v) => String(v ?? "").toLowerCase().includes(term));
}

function renderPagination(total, page) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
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

export function mountAdmin(root, { section, account, navigate, toast }) {
  const config = sections[section] || sections.accounts;
  let page = 1;
  let filters = {};

  function emptyTable(title) {
    return `<div class="empty-state empty-state--flat">
      <span class="empty-orb">${icon("search", 20)}</span>
      <h3>${html(title)}</h3>
      <p>可尝试更换关键词或清除当前筛选条件。</p>
    </div>`;
  }

  function accountsView(state) {
    const total = state.accounts.length;
    const activeCount = state.accounts.filter((u) => u.active).length;
    const inactiveCount = total - activeCount;
    const adminCount = state.accounts.filter((u) => u.roles.includes("Admin")).length;

    const filtered = state.accounts.filter((u) => {
      const okQuery = matches(filters.query, u.name, u.username);
      const okStatus = !filters.status || (filters.status === "active") === u.active;
      const okRole =
        !filters.role ||
        (filters.role === "Admin" ? u.roles.includes("Admin") : !u.roles.includes("Admin"));
      return okQuery && okStatus && okRole;
    });

    const pages = Math.max(1, Math.ceil(filtered.length / pageSize));
    page = Math.min(page, pages);
    const start = (page - 1) * pageSize;
    const shown = filtered.slice(start, start + pageSize);

    return `<div class="metric-grid">
        <div class="metric-card"><small>全部账号</small><strong>${total}</strong></div>
        <div class="metric-card"><small>正常使用</small><strong style="color:var(--good);">${activeCount}</strong></div>
        <div class="metric-card"><small>已停用</small><strong style="color:var(--ink-muted);">${inactiveCount}</strong></div>
        <div class="metric-card"><small>系统管理员</small><strong style="color:var(--accent-ink);">${adminCount}</strong></div>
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
                    const tone = (start + idx) % 4;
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
                      <td><span class="badge badge-dot ${u.active ? "badge--good" : ""}">${u.active ? "正常" : "已停用"}</span></td>
                      <td class="col-right">
                        <div class="row-actions">
                          <button type="button" class="btn btn-ghost btn-sm" data-row-action="roles" data-account-id="${html(u.id)}">分配角色</button>
                          <button type="button" class="btn btn-ghost btn-sm" data-row-action="reset" data-account-id="${html(u.id)}">重置密码</button>
                          <button type="button" class="btn ${u.active ? "btn-danger-ghost" : "btn-secondary"} btn-sm" data-row-action="status" data-account-id="${html(u.id)}">${u.active ? "停用" : "启用"}</button>
                        </div>
                      </td>
                    </tr>`;
                  })
                  .join("")}</tbody>
              </table></div>`
            : emptyTable("没有找到匹配的用户账号")
        }
        ${renderPagination(filtered.length, page)}
      </div>`;
  }

  function rolesView(state) {
    const groups = [...new Set(permissionCatalog.map((p) => p.group))];
    const rowsHtml = groups
      .map((group) => {
        const items = permissionCatalog.filter((p) => p.group === group);
        return (
          `<tr class="role-group-row"><td colspan="4">${html(group)}</td></tr>` +
          items
            .map((perm) => {
              const cols = roleCatalog
                .map(({ key: role }) => {
                  if (!perm.roles.includes(role)) {
                    return `<td class="col-center"><span class="perm-absent" aria-label="不可分配">—</span></td>`;
                  }
                  const checked = state.permissions[role]?.includes(perm.key);
                  return `<td class="col-center">
                    <button type="button" class="switch" role="switch" aria-checked="${checked}"
                      aria-label="${roleNames[role]} · ${html(perm.label)}"
                      data-perm-role="${role}" data-perm-key="${html(perm.key)}"></button>
                  </td>`;
                })
                .join("");
              return `<tr>
                <td>
                  <div class="cell-title">${html(perm.label)}</div>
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
        <span><strong>RBAC0 安全边界：</strong>仅可开关矩阵中的允许配置项；标示「—」的留空项为刻意设定，不可跨角色授予。</span>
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

  function metadataView(state) {
    const people = new Map(state.accounts.map((u) => [u.id, u]));
    const items = state.diagrams
      .map((d) => ({
        title: d.title,
        creator: people.get(d.creatorId)?.name ?? "未知用户",
        bytes: d.bytes,
        createdAt: d.createdAt,
        updatedAt: d.updatedAt,
        recycled: Boolean(d.deletedAt),
      }))
      .filter((d) => matches(filters.query, d.title, d.creator))
      .sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));

    const pages = Math.max(1, Math.ceil(items.length / pageSize));
    page = Math.min(page, pages);
    const start = (page - 1) * pageSize;
    const shown = items.slice(start, start + pageSize);

    return `<div class="callout" style="margin-bottom:18px;">
        ${icon("lock", 16)}
        <span><strong>内容隔离规范：</strong>本视图仅展示全站元数据，不提供任何图形内容读取、预览或导出入口。</span>
      </div>
      <div class="surface">
        <form class="filter-bar filter-bar--flush" data-admin-filter novalidate>
          <label class="field field--wide">
            <span class="field-label">检索图文档</span>
            <input class="input" type="search" name="query" value="${html(filters.query)}" placeholder="输入标题或创建者姓名">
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
                      <td class="cell-nowrap">${html(d.creator)}</td>
                      <td class="cell-nowrap"><span class="badge ${d.recycled ? "badge--warn" : "badge--good"}">${d.recycled ? "回收站" : "正常"}</span></td>
                      <td class="cell-nowrap mono" style="font-size:12px;">${formatBytes(d.bytes)}</td>
                      <td class="cell-nowrap mono" style="font-size:12px;color:var(--ink-muted);">${timestamp(d.createdAt)}</td>
                      <td class="cell-nowrap mono" style="font-size:12px;color:var(--ink-muted);">${timestamp(d.updatedAt)}</td>
                    </tr>`,
                  )
                  .join("")}</tbody>
              </table></div>`
            : emptyTable("没有匹配的图文档元数据")
        }
        ${renderPagination(items.length, page)}
      </div>`;
  }

  function logsView(state) {
    const people = new Map(state.accounts.map((u) => [u.id, u]));
    const startDay = filters.from ? new Date(`${filters.from}T00:00:00`) : null;
    const endDay = filters.to ? new Date(`${filters.to}T00:00:00`) : null;
    if (endDay) endDay.setDate(endDay.getDate() + 1);

    const entries = state.logs
      .map((entry) => ({
        ...entry,
        operator: people.get(entry.actorId)?.name || (entry.actorId === "guest" ? "访客" : "系统"),
        username: people.get(entry.actorId)?.username || "",
      }))
      .filter((e) => {
        const dt = new Date(e.createdAt);
        return (
          matches(filters.operator, e.operator, e.username) &&
          matches(filters.target, e.target) &&
          (!startDay || dt >= startDay) &&
          (!endDay || dt < endDay)
        );
      })
      .sort((a, b) => b.createdAt.localeCompare(a.createdAt));

    const pages = Math.max(1, Math.ceil(entries.length / pageSize));
    page = Math.min(page, pages);
    const start = (page - 1) * pageSize;
    const shown = entries.slice(start, start + pageSize);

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
                      <div class="cell-title">${html(e.operator)}</div>
                      ${e.username ? `<div class="cell-sub mono">@${html(e.username)}</div>` : ""}
                    </td>
                    <td class="cell-nowrap"><span class="badge ${isWarn ? "badge--warn" : "badge--accent"}">${html(e.action)}</span></td>
                    <td>${html(e.target)}</td>
                  </tr>`;
                })
                .join("")}</tbody>
            </table></div>`
          : emptyTable("没有匹配的操作日志记录")
      }
      ${renderPagination(entries.length, page)}
    </div>`;
  }

  const viewMap = {
    accounts: accountsView,
    roles: rolesView,
    metadata: metadataView,
    logs: logsView,
  };

  function draw() {
    const state = readState();
    const current = state.accounts.find((u) => u.id === account.id);
    const permitted = current?.active && hasPermission(state, current, config.permission);
    if (!permitted) {
      root.innerHTML = `<div class="empty-state">
        <span class="empty-orb">${icon("shield", 22)}</span>
        <h3>无法访问「${html(config.title)}」</h3>
        <p>当前账号不具备访问此管理模块所需的权限点。</p>
        <button type="button" class="btn btn-primary" data-admin-back>返回个人工作台</button>
      </div>`;
      return;
    }

    root.innerHTML = `<header class="page-head">
        <div>
          <h1>${html(config.title)}</h1>
          <p>${html(config.description)}</p>
        </div>
        <div class="page-head-actions">
          ${
            section === "accounts"
              ? `<button type="button" class="btn btn-primary" data-admin-add>${icon("plus", 15)}<span>新增用户</span></button>`
              : ""
          }
        </div>
      </header>
      ${(viewMap[section] || accountsView)(state)}`;
  }

  function mutateAdmin(actionName, target, apply) {
    const err = updateState((state) => {
      const current = state.accounts.find((u) => u.id === account.id);
      if (!current?.active || !hasPermission(state, current, "admin.user_manage")) {
        return "当前账号无权执行此管理操作。";
      }
      const fail = apply(state);
      if (fail) return fail;
      logAction(state, account.id, actionName, target);
      return null;
    });
    if (err) throw new Error(err);
    draw();
    toast(`${actionName}已完成`);
  }

  function openAddAccount() {
    openModal({
      title: "新增系统用户",
      subtitle: "默认授予注册用户（User）角色，初始密码为 demo1234。",
      body: `<label class="field">
          <span class="field-label">显示姓名</span>
          <input class="input" name="name" required maxlength="24" autofocus placeholder="例如：李然">
        </label>
        <label class="field">
          <span class="field-label">登录账号</span>
          <input class="input mono" name="username" required minlength="3" maxlength="24" placeholder="3–24 位英文字母、数字或下划线">
        </label>`,
      submitLabel: "创建账号",
      onSubmit(fields, _node, form) {
        const name = String(fields.get("name") ?? "").trim();
        const username = String(fields.get("username") ?? "").trim().toLowerCase();
        if (!name) {
          form.elements.name?.setAttribute("aria-invalid", "true");
          throw new Error("请输入显示姓名。");
        }
        if (!/^[a-z0-9_]{3,24}$/.test(username)) {
          form.elements.username?.setAttribute("aria-invalid", "true");
          throw new Error("登录账号须为 3 至 24 位英文字母、数字或下划线。");
        }
        mutateAdmin("新建账号", username, (state) => {
          if (state.accounts.some((u) => u.username.toLowerCase() === username)) {
            form.elements.username?.setAttribute("aria-invalid", "true");
            return "该登录账号已存在，请换一个账号名。";
          }
          state.accounts.push({
            id: newId(),
            username,
            name,
            roles: ["User"],
            active: true,
            grid: true,
            password: "demo1234",
          });
          filters = {};
          page = Math.ceil(state.accounts.length / pageSize);
          return null;
        });
      },
    });
  }

  function handleRowAction(action, id) {
    const user = readState().accounts.find((u) => u.id === id);
    if (!user) {
      toast("该用户账号已不存在");
      draw();
      return;
    }

    if (action === "roles") {
      openModal({
        title: "分配用户角色",
        subtitle: `${user.name}（@${user.username}）`,
        body: `<label class="check-line"><input type="checkbox" checked disabled><span>注册用户（User）· 基础必选角色</span></label>
          <label class="check-line"><input type="checkbox" name="admin" ${user.roles.includes("Admin") ? "checked" : ""}><span>系统管理员（Admin）· 拥有后台管理权限</span></label>
          <p class="field-hint">具备双角色的管理员可在工作台管理自己的图，但不可查阅他人图内容。</p>`,
        submitLabel: "保存角色",
        onSubmit(fields) {
          mutateAdmin("授予角色", user.name, (state) => {
            const target = state.accounts.find((u) => u.id === user.id);
            if (!target) return "目标账号不存在。";
            target.roles = fields.has("admin") ? ["User", "Admin"] : ["User"];
            return null;
          });
        },
      });
    }

    if (action === "status") {
      const nextLabel = user.active ? "停用账号" : "启用账号";
      openModal({
        title: nextLabel,
        subtitle: `${user.name}（@${user.username}）`,
        body: `<div class="callout ${user.active ? "callout--warn" : "callout--accent"}">
          ${icon(user.active ? "warn" : "info", 16)}
          <span>${user.active ? "停用后该账号将无法登录或继续使用系统。" : "重新启用后，该账号可立即恢复登录。"}</span>
        </div>`,
        submitLabel: nextLabel,
        danger: user.active,
        onSubmit() {
          mutateAdmin(nextLabel, user.name, (state) => {
            const target = state.accounts.find((u) => u.id === user.id);
            if (!target) return "目标账号不存在。";
            target.active = !user.active;
            return null;
          });
        },
      });
    }

    if (action === "reset") {
      openModal({
        title: "重置用户密码",
        subtitle: `${user.name}（@${user.username}）`,
        body: `<label class="field">
            <span class="field-label">新密码</span>
            <input class="input" type="text" name="newPassword" value="demo1234" required minlength="8" autofocus>
            <span class="field-hint">重置后原密码立即失效，未停用账号可使用新密码登录。</span>
          </label>`,
        submitLabel: "确认重置",
        onSubmit(fields, _node, form) {
          const pw = String(fields.get("newPassword") ?? "");
          if (pw.length < 8) {
            form.elements.newPassword?.setAttribute("aria-invalid", "true");
            throw new Error("新密码长度不得少于 8 位。");
          }
          mutateAdmin("重置密码", user.name, (state) => {
            const target = state.accounts.find((u) => u.id === user.id);
            if (!target) return "目标账号不存在。";
            target.password = pw;
            return null;
          });
        },
      });
    }
  }

  root.addEventListener("submit", (event) => {
    const form = event.target.closest("[data-admin-filter]");
    if (!form) return;
    event.preventDefault();
    const next = Object.fromEntries(new FormData(form));
    const errBox = form.querySelector(".filter-bar-error");
    if (next.from && next.to && next.from > next.to) {
      errBox.textContent = "结束日期不能早于开始日期，请重新选择。";
      errBox.hidden = false;
      form.elements.to?.setAttribute("aria-invalid", "true");
      return;
    }
    errBox.hidden = true;
    filters = next;
    page = 1;
    draw();
  });

  root.addEventListener("click", (event) => {
    const btn = event.target.closest("button");
    if (!btn || !root.contains(btn)) return;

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
      draw();
      return;
    }
    if (btn.dataset.adminPage) {
      page = Number(btn.dataset.adminPage);
      draw();
      return;
    }
    if (btn.dataset.rowAction) {
      handleRowAction(btn.dataset.rowAction, btn.dataset.accountId);
      return;
    }

    const { permRole, permKey } = btn.dataset;
    if (permRole && permKey) {
      const def = permissionCatalog.find((p) => p.key === permKey);
      if (!def?.roles.includes(permRole)) return;
      const enabled = btn.getAttribute("aria-checked") === "true";
      try {
        mutateAdmin(
          enabled ? "停用角色权限" : "启用角色权限",
          `${roleNames[permRole]} · ${def.label}`,
          (state) => {
            const list = state.permissions[permRole];
            if (enabled) state.permissions[permRole] = list.filter((k) => k !== permKey);
            else if (!list.includes(permKey)) list.push(permKey);
            return null;
          },
        );
        const focusTarget = Array.from(root.querySelectorAll("[data-perm-key]")).find(
          (el) => el.dataset.permRole === permRole && el.dataset.permKey === permKey,
        );
        focusTarget?.focus();
      } catch (e) {
        toast(e.message);
      }
    }
  });

  draw();
}
