import { mountAdmin } from "./admin.js";
import { mountEditor, openShareDialog, renderDiagramPreview } from "./editor.js";
import { mountParticleField } from "./particles.js";
import {
  activeLinkCount,
  cleanupExpiredSnapshots,
  diagramContent,
  getAccess,
  hasPermission,
  linkStatus,
  readState,
  updateState,
} from "./store.js";
import { escapeHtml as html, icon, shortDate, timestamp } from "./ui.js";
import { runWorkspaceAction } from "./workspace-actions.js";

const app = document.querySelector("#app");
const sessionKey = "diagram-prototype-v2-account";
const viewKey = "diagram-prototype-v2-view";
const pageSize = 8;
const recycleRetention = 30 * 24 * 60 * 60 * 1000;

const pages = {
  mine: "我的图",
  recycle: "回收站",
  search: "搜索流程图",
  settings: "个人设置",
};

const adminPages = {
  accounts: ["用户管理", "users", "admin.user_manage"],
  roles: ["角色权限", "shield", "admin.user_manage"],
  metadata: ["图文档信息", "database", "admin.metadata_view"],
  logs: ["操作日志", "activity", "admin.log_view"],
};

const demoRoles = {
  lin: "注册用户 · 所有者",
  chen: "注册用户 · 编辑协作者",
  zhou: "注册用户 · 查看协作者",
  admin: "系统管理员 · 双角色",
};

let data;
let account;
let route;
let releaseEditor;
let releaseParticles;

function createListState(storageKey) {
  const view = localStorage.getItem(storageKey) === "list" ? "list" : "grid";
  return { page: 1, sort: "updated", view, storageKey };
}

const lists = {
  diagrams: createListState(viewKey),
  collaborations: createListState(viewKey + "-collaborations"),
};

function listFor(control) {
  return lists[control.closest("[data-ws-list]")?.dataset.wsList] ?? lists.diagrams;
}

function currentRoute() {
  const raw = location.hash.startsWith("#/") ? location.hash.slice(2) : "";
  const [path, query] = raw.split("?");
  const [section = "mine", id = ""] = (path || "mine").split("/");
  return { section, id, query: new URLSearchParams(query) };
}

function navigate(path) {
  const hash = "#/" + path;
  if (location.hash === hash) {
    render();
    return;
  }
  location.hash = hash;
}

function toast(message) {
  const item = document.createElement("div");
  item.className = "toast";
  item.innerHTML = icon("check", 15) + `<span>${html(message)}</span>`;
  document.querySelector("#notifications").append(item);
  setTimeout(() => item.remove(), 3200);
}

function context() {
  return { account, navigate, toast, render };
}

function allowed(key) {
  return hasPermission(data, account, key);
}

function personalFolders() {
  return data.folders.filter((f) => f.ownerId === account.id);
}

function brand(href = "#/mine") {
  return `<a class="brand-lockup" href="${href}"><span class="brand-orb">${icon("logo", 17)}</span><span>流程台</span></a>`;
}

function heroFlowSvg() {
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 420 170" fill="none" aria-hidden="true">
    <g stroke="#94a3b8" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round">
      <path d="M12 86h28m76 0h42m66 0h26a10 10 0 0 0 10-10V52a10 10 0 0 1 10-10h34"/>
      <path d="M224 86h26a10 10 0 0 1 10 10v24a10 10 0 0 0 10 10h34m76-88h26m-26 88h26"/>
      <path d="m152 81 6 5-6 5m146-54 6 5-6 5m0 78 6 5-6 5"/>
    </g>
    <circle cx="12" cy="86" r="3.5" fill="#4285f4"/>
    <circle cx="408" cy="42" r="3.5" fill="#10b981"/>
    <circle cx="408" cy="130" r="3.5" fill="#f59e0b"/>
    <rect x="40" y="66" width="76" height="40" rx="20" fill="#ffffff" stroke="#10b981" stroke-width="1.6"/>
    <polygon points="191,50 225,86 191,122 157,86" fill="#121316" stroke="#121316" stroke-width="1.5"/>
    <rect x="304" y="22" width="76" height="40" rx="11" fill="#ffffff" stroke="#4285f4" stroke-width="1.6"/>
    <rect x="304" y="110" width="76" height="40" rx="11" fill="#ffffff" stroke="#f59e0b" stroke-width="1.6"/>
    <g font-size="12.5" font-weight="600" text-anchor="middle" dominant-baseline="central" font-family="inherit">
      <text x="78" y="86" fill="#065f46">发起</text>
      <text x="191" y="86" fill="#ffffff">审核</text>
      <text x="342" y="42" fill="#1d4ed8">通过</text>
      <text x="342" y="130" fill="#b45309">退回</text>
    </g>
  </svg>`;
}

function navEntry(path, label, symbol, active = false, folderColor = "") {
  const lead = folderColor
    ? `<span class="nav-folder-dot tone-${html(folderColor)}" aria-hidden="true"></span>`
    : icon(symbol, 16);
  return `<a class="nav-entry" href="#/${path}" ${active ? 'aria-current="page"' : ""}>${lead}<span class="nav-entry-text">${html(label)}</span></a>`;
}

function menuAction(actionName, label, symbol, id = "", className = "menu-item") {
  return `<button type="button" class="${className}" data-ws-action="${actionName}" data-id="${html(id)}">${symbol ? icon(symbol, 15) : ""}<span>${html(label)}</span></button>`;
}

function menu(label, entries) {
  if (!entries.length) return "";
  return `<details class="menu">
    <summary class="btn-icon btn-ghost btn-sm" aria-label="${html(label)}" title="${html(label)}">${icon("more", 16)}</summary>
    <div class="menu-popover">${entries.join("")}</div>
  </details>`;
}

function sidebar() {
  const inAdmin = route.section === "admin";
  const userNav = [
    navEntry("mine", "我的图", "files", route.section === "mine"),
    navEntry("recycle", "回收站", "trash", route.section === "recycle"),
  ].join("");

  const folderLinks = personalFolders()
    .map((folder) =>
      navEntry(
        `folder/${folder.id}`,
        folder.name,
        "folder",
        route.section === "folder" && route.id === folder.id,
        folder.color,
      ),
    )
    .join("");

  const enabledAdminPages = Object.entries(adminPages).filter(([, [, , permission]]) => allowed(permission));
  const adminNav = enabledAdminPages
    .map(([key, [label, symbol]]) => navEntry(`admin/${key}`, label, symbol, route.id === key || (!route.id && key === "accounts")))
    .join("");

  const switchLink = inAdmin
    ? navEntry("mine", "个人工作台", "flow")
    : account.roles.includes("Admin") && enabledAdminPages.length
      ? navEntry(`admin/${enabledAdminPages[0][0]}`, "管理后台", "shield")
      : "";

  const demos = ["lin", "chen", "zhou", "admin"]
    .map((id) => data.accounts.find((u) => u.id === id))
    .filter((u) => u?.active);

  return `<aside class="sidebar">
    ${brand()}
    <nav class="side-nav" aria-label="${inAdmin ? "管理后台" : "个人工作台"}">
      ${
        inAdmin
          ? `<div class="nav-heading">管理后台</div>${adminNav}`
          : `<div class="nav-heading">个人工作台</div>${userNav}
             <div class="nav-heading nav-heading--spaced">
               <span>我的文件夹</span>
               <button type="button" class="btn-icon btn-ghost btn-sm" style="width:24px;height:24px;" data-ws-action="new-folder" aria-label="新建文件夹" title="新建文件夹">${icon("plus", 14)}</button>
             </div>
             ${folderLinks}`
      }
    </nav>
    <div class="side-bottom">
      ${switchLink}
      ${navEntry("settings", "个人设置", "settings", route.section === "settings")}
      <details class="menu side-account">
        <summary aria-label="账号菜单">
          <span class="avatar${account.roles.includes("Admin") ? " avatar--obsidian" : ""}">${html(account.name.slice(0, 1))}</span>
          <span class="account-info">
            <strong>${html(account.name)}</strong>
            <small>${account.roles.includes("Admin") ? "系统管理员" : "演示账号"}</small>
          </span>
          ${icon("down", 14)}
        </summary>
        <div class="menu-popover menu-popover--up">
          <div class="menu-label">快速切换演示身份</div>
          ${demos
            .map(
              (u) => `<button type="button" class="menu-item" data-ws-action="demo-login" data-id="${html(u.id)}">
                ${icon(u.id === account.id ? "check" : "switch", 14)}<span>${html(u.name)}</span>
              </button>`,
            )
            .join("")}
          <div class="menu-divider"></div>
          ${menuAction("switch-account", "前往登录页", "lock")}
          ${menuAction("sign-out", "退出登录", "logout")}
        </div>
      </details>
    </div>
  </aside>`;
}

function topbar(title) {
  const inAdmin = route.section === "admin";
  const adminStart = Object.keys(adminPages).find((sec) => allowed(adminPages[sec][2]));
  const startPage = inAdmin && adminStart ? `admin/${adminStart}` : "mine";
  return `<header class="topbar">
    <nav class="breadcrumb" aria-label="当前位置">
      <a href="#/${startPage}">${inAdmin ? "管理后台" : "工作台"}</a>
      ${icon("chevron", 13)}
      <span aria-current="page">${html(title)}</span>
    </nav>
    ${
      inAdmin
        ? ""
        : `<form class="top-search" data-ws-form="search">
            ${icon("search", 15)}
            <input type="search" name="title" aria-label="全局搜索流程图" placeholder="搜索流程图" value="${html(route.query.get("title") ?? "")}" maxlength="100">
            <button type="submit" aria-label="搜索" title="搜索">${icon("arrow", 14)}</button>
          </form>`
    }
  </header>`;
}

function folderActions(folder) {
  return menu(`${folder.name}操作`, [
    menuAction("rename-folder", "重命名", "edit", folder.id),
    menuAction("remove-folder", "删除文件夹", "trash", folder.id, "menu-item menu-item--danger"),
  ]);
}

function folderCard(folder, mine) {
  const count = mine.filter((d) => d.folderId === folder.id).length;
  return `<article class="folder-card">
    <a href="#/folder/${html(folder.id)}">
      <span class="folder-icon tone-${html(folder.color)}">${icon("folder", 19)}</span>
      <span class="folder-label">
        <strong>${html(folder.name)}</strong>
        <small class="num">${count} 张图</small>
      </span>
    </a>
    ${folderActions(folder)}
  </article>`;
}

function diagramActions(diagram) {
  const access = getAccess(diagram, account);
  const owner = access === "owner";
  const canEdit = owner ? allowed("diagram.edit_own") : access === "edit" && allowed("diagram.edit_shared");
  const entries = [];
  if (owner && canEdit) {
    entries.push(
      menuAction("rename-diagram", "重命名", "edit", diagram.id),
      menuAction("move-diagram", "移动到文件夹", "folder", diagram.id),
    );
  }
  if (canEdit && allowed("diagram.create")) {
    entries.push(menuAction("copy-diagram", "复制", "copy", diagram.id));
  }
  if (owner && (allowed("diagram.share") || allowed("diagram.transfer"))) {
    entries.push(menuAction("share", "分享与协作者", "link", diagram.id));
  }
  if (owner && allowed("diagram.delete_own")) {
    if (entries.length) entries.push('<div class="menu-divider"></div>');
    entries.push(menuAction("recycle-diagram", "移入回收站", "trash", diagram.id, "menu-item menu-item--danger"));
  }
  return menu(`${diagram.title}操作`, entries);
}

function diagramLocation(diagram) {
  if (diagram.ownerId !== account.id) {
    const owner = data.accounts.find((u) => u.id === diagram.ownerId);
    const editLabel = getAccess(diagram, account) === "edit" && allowed("diagram.edit_shared") ? "可编辑" : "仅查看";
    return `${owner?.name ?? "未知用户"} · ${editLabel}`;
  }
  return data.folders.find((f) => f.id === diagram.folderId)?.name ?? "根目录";
}

function diagramCard(diagram) {
  const content = diagramContent(diagram);
  const cover = content.nodes?.length
    ? renderDiagramPreview(content, diagram.theme, { compact: true })
    : `<div class="cover-empty">${icon("flow", 28)}</div>`;
  const href = `#/editor/${html(diagram.id)}`;
  const isOwner = diagram.ownerId === account.id;
  const ver = diagram.versions[0]?.number;
  const links = isOwner ? activeLinkCount(diagram) : 0;
  const collabs = isOwner ? diagram.collaborators.length : 0;
  const canEdit = isOwner
    ? allowed("diagram.edit_own")
    : getAccess(diagram, account) === "edit" && allowed("diagram.edit_shared");

  const leftPill = isOwner
    ? `<span class="cover-pill">${html(diagramLocation(diagram))}</span>`
    : `<span class="cover-pill ${canEdit ? "cover-pill--accent" : ""}">${canEdit ? "可编辑" : "仅查看"}</span>`;

  const rightPill =
    isOwner && (links || collabs)
      ? `<span class="cover-pill cover-pill--accent">${links ? `${icon("link", 11)}${links}` : ""}${links && collabs ? " · " : ""}${collabs ? `${icon("users", 11)}${collabs}` : ""}</span>`
      : "";

  return `<article class="diagram-card">
    <a class="diagram-cover" href="${href}" aria-label="打开${html(diagram.title)}">
      ${cover}
      <div class="cover-top-row">${leftPill}${rightPill}</div>
      <span class="cover-open-pill">${canEdit ? "打开画布" : "只读打开"} ${icon("arrow", 12)}</span>
    </a>
    <div class="diagram-foot">
      <a class="diagram-info" href="${href}">
        <span class="diagram-title">${html(diagram.title)}</span>
        <span class="diagram-meta">
          <span>${html(diagramLocation(diagram))}</span>
          <span>·</span>
          <span class="num" title="${timestamp(diagram.updatedAt)}">${shortDate(diagram.updatedAt)}</span>
          ${ver ? `<span>·</span><span class="mono">v${ver}</span>` : ""}
        </span>
      </a>
      ${diagramActions(diagram)}
    </div>
  </article>`;
}

function diagramTable(diagrams, footerHtml = "") {
  return `<div class="surface"><div class="table-scroll"><table class="data-table">
    <thead><tr>
      <th scope="col" style="width:37%;">名称</th>
      <th scope="col" style="width:24%;">位置 / 协作权限</th>
      <th scope="col" style="width:10%;">版本</th>
      <th scope="col" style="width:19%;">更新时间</th>
      <th scope="col" class="col-right" style="width:10%;">操作</th>
    </tr></thead>
    <tbody>${diagrams
      .map((d) => {
        const content = diagramContent(d);
        const mini = content.nodes?.length
          ? renderDiagramPreview(content, d.theme, { compact: true, labels: false })
          : icon("flow", 15);
        const ver = d.versions[0]?.number;
        return `<tr>
          <td>
            <a class="table-diagram-link" href="#/editor/${html(d.id)}">
              <span class="table-thumb" aria-hidden="true">${mini}</span>
              <span style="overflow:hidden;text-overflow:ellipsis;white-space:nowrap;">${html(d.title)}</span>
            </a>
          </td>
          <td class="cell-nowrap">${html(diagramLocation(d))}</td>
          <td class="cell-nowrap">${ver ? `<span class="badge badge--mono">v${ver}</span>` : "—"}</td>
          <td class="cell-nowrap mono" style="font-size:12px;color:var(--ink-muted);">${timestamp(d.updatedAt)}</td>
          <td class="col-right">${diagramActions(d) || "—"}</td>
        </tr>`;
      })
      .join("")}</tbody>
  </table></div>${footerHtml}</div>`;
}

function emptyState(symbol, title, description, extra = "") {
  return `<div class="empty-state">
    <span class="empty-orb" aria-hidden="true">${icon(symbol, 22)}</span>
    <h3>${html(title)}</h3>
    <p>${html(description)}</p>
    ${extra}
  </div>`;
}

function pagination(items, list, floating = false) {
  const last = Math.max(1, Math.ceil(items.length / pageSize));
  list.page = Math.min(Math.max(1, list.page), last);
  const { page } = list;
  return `<nav class="pagination${floating ? " pagination--floating" : ""}" aria-label="分页">
    <span class="num">共 ${items.length} 项 · 第 ${page} / ${last} 页</span>
    <div class="pagination-controls">
      <button class="page-btn" type="button" data-ws-page="${page - 1}" aria-label="上一页" ${page <= 1 ? "disabled" : ""}>${icon("left", 14)}</button>
      ${Array.from({ length: last }, (_, idx) => {
        const num = idx + 1;
        return `<button class="page-btn" type="button" data-ws-page="${num}" aria-label="第 ${num} 页" ${num === page ? 'aria-current="page"' : ""}>${num}</button>`;
      }).join("")}
      <button class="page-btn" type="button" data-ws-page="${page + 1}" aria-label="下一页" ${page >= last ? "disabled" : ""}>${icon("chevron", 14)}</button>
    </div>
  </nav>`;
}

function diagramSection(diagrams, empty, { heading = "流程图", listName = "diagrams", paginated = true } = {}) {
  const list = lists[listName];
  const criteria = {
    updated: (a, b) => b.updatedAt.localeCompare(a.updatedAt),
    created: (a, b) => b.createdAt.localeCompare(a.createdAt),
    name: (a, b) => a.title.localeCompare(b.title, "zh-CN"),
  };
  const sorted = [...diagrams].sort(criteria[list.sort] ?? criteria.updated);
  const last = Math.max(1, Math.ceil(sorted.length / pageSize));
  list.page = Math.min(Math.max(1, list.page), last);
  const shown = paginated ? sorted.slice((list.page - 1) * pageSize, list.page * pageSize) : sorted;

  const contentHtml = shown.length
    ? list.view === "grid"
      ? `<div class="diagram-grid">${shown.map(diagramCard).join("")}</div>${paginated ? pagination(sorted, list, true) : ""}`
      : diagramTable(shown, paginated ? pagination(sorted, list, false) : "")
    : empty;

  return `<section class="section" data-ws-list="${listName}" aria-labelledby="${listName}-heading">
    <div class="section-head">
      <h2 id="${listName}-heading">${html(heading)}<span class="section-count" aria-hidden="true">${diagrams.length}</span></h2>
      <div class="toolbar">
        <label class="select-pill">${icon("sort", 14)}
          <select name="sort" data-ws-change="sort" aria-label="排序方式">
            <option value="updated" ${list.sort === "updated" ? "selected" : ""}>最近更新</option>
            <option value="created" ${list.sort === "created" ? "selected" : ""}>最近创建</option>
            <option value="name" ${list.sort === "name" ? "selected" : ""}>按名称</option>
          </select>
        </label>
        <div class="view-toggle" aria-label="视图方式">
          <button type="button" aria-pressed="${list.view === "grid"}" aria-label="网格视图" title="网格视图" data-ws-view="grid">${icon("grid", 15)}</button>
          <button type="button" aria-pressed="${list.view === "list"}" aria-label="列表视图" title="列表视图" data-ws-view="list">${icon("list", 15)}</button>
        </div>
      </div>
    </div>
    ${contentHtml}
  </section>`;
}

function pageHeading(title, description, buttons = "") {
  return `<div class="page-head"><div><h1>${html(title)}</h1><p>${html(description)}</p></div><div class="page-head-actions">${buttons}</div></div>`;
}

function createButton(folderId = "", large = false) {
  return allowed("diagram.create")
    ? `<button type="button" class="btn btn-primary${large ? " btn-lg" : ""}" data-ws-action="new-diagram" data-id="${html(folderId)}">${icon("plus", 15)}<span>新建流程图</span></button>`
    : "";
}

function workspaceHome(mine, collaborations) {
  const folders = personalFolders();
  const importButton = allowed("diagram.create")
    ? `<button type="button" class="btn btn-secondary btn-lg" data-ws-action="import-diagram">${icon("upload", 15)}<span>导入 .drawio</span></button>`
    : "";

  return `<section class="home-hero">
    <canvas class="hero-canvas" data-particle-canvas="hero" aria-hidden="true"></canvas>
    <div class="hero-content">
      <h1>我的图</h1>
      <p>创建、整理和分享你的流程图</p>
      <div class="hero-actions">${createButton("", true)}${importButton}</div>
    </div>
    <div class="hero-graphic">${heroFlowSvg()}</div>
  </section>

  <section class="section">
    <div class="section-head">
      <h2>文件夹<span class="section-count">${folders.length}</span></h2>
      <button type="button" class="btn btn-ghost btn-sm" data-ws-action="new-folder">${icon("folderPlus", 15)}<span>新建文件夹</span></button>
    </div>
    ${
      folders.length
        ? `<div class="folders">${folders.map((folder) => folderCard(folder, mine)).join("")}</div>`
        : emptyState("folder", "还没有文件夹", "新建文件夹来整理流程图。")
    }
  </section>

  ${diagramSection(mine, emptyState("flow", "还没有流程图", "新建或导入一张图开始使用。", createButton()), {
    heading: "流程图",
    listName: "diagrams",
    paginated: true,
  })}

  ${diagramSection(collaborations, emptyState("users", "还没有协作流程图", "其他用户授权后，相关流程图会出现在这里。"), {
    heading: "我的协作",
    listName: "collaborations",
    paginated: false,
  })}`;
}

function recyclePage(diagrams) {
  const recycled = diagrams
    .filter((d) => d.deletedAt && d.ownerId === account.id)
    .sort((a, b) => b.deletedAt.localeCompare(a.deletedAt));
  const list = lists.diagrams;
  const last = Math.max(1, Math.ceil(recycled.length / pageSize));
  list.page = Math.min(Math.max(1, list.page), last);
  const shown = recycled.slice((list.page - 1) * pageSize, list.page * pageSize);

  return (
    pageHeading("回收站", "已删除的流程图保留 30 天，期间可以还原。") +
    (shown.length
      ? `<div class="surface" data-ws-list="diagrams"><div class="table-scroll"><table class="data-table">
          <thead><tr>
            <th scope="col" style="width:36%;">名称</th>
            <th scope="col" style="width:24%;">移入时间</th>
            <th scope="col" style="width:16%;">剩余天数</th>
            <th scope="col" class="col-right" style="width:24%;">处理</th>
          </tr></thead>
          <tbody>${shown
            .map((d) => {
              const daysLeft = Math.max(
                0,
                Math.ceil((Date.parse(d.deletedAt) + recycleRetention - Date.now()) / 86400000),
              );
              return `<tr>
                <td class="cell-title">${html(d.title)}</td>
                <td class="cell-nowrap mono" style="font-size:12px;color:var(--ink-muted);">${timestamp(d.deletedAt)}</td>
                <td class="cell-nowrap"><span class="badge ${daysLeft <= 5 ? "badge--warn" : ""} num">${daysLeft} 天</span></td>
                <td class="col-right"><div class="row-actions">
                  ${allowed("diagram.restore") ? `<button type="button" class="btn btn-secondary btn-sm" data-ws-action="restore-diagram" data-id="${html(d.id)}">${icon("restore", 13)}<span>还原</span></button>` : ""}
                  ${allowed("diagram.delete_own") ? `<button type="button" class="btn btn-danger-ghost btn-sm" data-ws-action="purge-diagram" data-id="${html(d.id)}">彻底删除</button>` : ""}
                </div></td>
              </tr>`;
            })
            .join("")}</tbody>
        </table></div>${pagination(recycled, list, false)}</div>`
      : emptyState("trash", "回收站为空", "移除的流程图会出现在这里。"))
  );
}

function searchPage(items) {
  const title = route.query.get("title") ?? "";
  const folder = route.query.get("folder") ?? "";
  const start = route.query.get("start") ?? "";
  const end = route.query.get("end") ?? "";

  const results = items.filter((d) => {
    const matchTitle = d.title.toLowerCase().includes(title.toLowerCase());
    const matchFolder = !folder || (folder === "root" ? !d.folderId : d.folderId === folder);
    const createdDay = timestamp(d.createdAt).slice(0, 10);
    return matchTitle && matchFolder && (!start || createdDay >= start) && (!end || createdDay <= end);
  });

  const locations = data.folders.filter(
    (item) => item.ownerId === account.id || items.some((d) => d.folderId === item.id),
  );

  return `${pageHeading("搜索流程图", "搜索你拥有或参与协作的流程图。")}
    <form class="filter-bar" data-ws-form="search" novalidate>
      <label class="field field--wide">
        <span class="field-label">标题</span>
        <input class="input" type="search" name="title" value="${html(title)}" placeholder="输入关键字" maxlength="100">
      </label>
      <label class="field">
        <span class="field-label">所属文件夹</span>
        <select class="select" name="folder">
          <option value="">全部文件夹</option>
          <option value="root" ${folder === "root" ? "selected" : ""}>根目录</option>
          ${locations.map((item) => `<option value="${html(item.id)}" ${folder === item.id ? "selected" : ""}>${html(item.name)}</option>`).join("")}
        </select>
      </label>
      <label class="field">
        <span class="field-label">创建起始日期</span>
        <input class="input" type="date" name="start" value="${html(start)}">
      </label>
      <label class="field">
        <span class="field-label">创建结束日期</span>
        <input class="input" type="date" name="end" value="${html(end)}">
      </label>
      <div class="filter-bar-actions">
        <button type="submit" class="btn btn-primary">筛选</button>
        <a class="btn btn-secondary" href="#/search">重置</a>
      </div>
      <p class="form-error filter-bar-error" role="alert" hidden></p>
    </form>
    ${diagramSection(results, emptyState("search", "没有找到匹配的流程图", "试试更换关键字或调整筛选条件。"), {
      heading: "搜索结果",
      listName: "diagrams",
      paginated: true,
    })}`;
}

function settingsPage() {
  return `${pageHeading("个人设置", "调整绘图偏好与账号设置。")}
    <div class="settings-stack">
      <section class="settings-card">
        <div class="settings-card-head">
          <h2>绘图偏好</h2>
          <p>此设置应用于之后新建的流程图，不改动已有图的网格状态。</p>
        </div>
        <div class="settings-row">
          <div>
            <strong>新建流程图时显示网格</strong>
            <p>开启后，新创建的画布将默认呈现精细参考点阵。</p>
          </div>
          <button type="button" class="switch" role="switch" aria-checked="${Boolean(account.grid)}" aria-label="新建流程图时显示网格" data-ws-toggle="grid"></button>
        </div>
        <div class="grid-preview-strip" aria-hidden="true">
          <div class="grid-preview-box${account.grid ? " grid-preview-box--active" : ""}">
            <span>点阵参考画布</span>
            <span class="grid-swatch grid-swatch--dots"></span>
          </div>
          <div class="grid-preview-box${!account.grid ? " grid-preview-box--active" : ""}">
            <span>纯净无网格画布</span>
            <span class="grid-swatch"></span>
          </div>
        </div>
      </section>

      <section class="settings-card">
        <div class="settings-card-head">
          <h2>账号设置</h2>
          <p>管理你的登录密码与身份信息。</p>
        </div>
        <div class="settings-row">
          <div class="person-cell">
            <span class="avatar${account.roles.includes("Admin") ? " avatar--obsidian" : ""}" style="width:40px;height:40px;font-size:15px;">${html(account.name.slice(0, 1))}</span>
            <div>
              <strong>${html(account.name)}</strong>
              <p class="mono">账号 ${html(account.username)} · ${account.roles.map((r) => (r === "Admin" ? "系统管理员" : "注册用户")).join(" / ")}</p>
            </div>
          </div>
          <button type="button" class="btn btn-secondary" data-ws-action="password">${icon("lock", 14)}<span>修改密码</span></button>
        </div>
      </section>
    </div>`;
}

function renderLogin() {
  const demos = ["lin", "chen", "zhou", "admin"]
    .map((id) => data.accounts.find((user) => user.id === id))
    .filter((user) => user?.active);

  app.innerHTML = `<div class="login-page">
    <div class="login-art">
      <canvas class="login-art-canvas" data-particle-canvas="login" aria-hidden="true"></canvas>
      <div class="login-art-top">${brand("#/login")}</div>
      <div class="login-art-mid">${heroFlowSvg()}</div>
      <div class="login-art-foot">
        <h2>从第一张流程图开始</h2>
        <p>面向个人用户的轻盈流程图绘制、版本回滚与安全共享工作台。</p>
      </div>
    </div>
    <main class="login-main">
      <form class="login-form" data-ws-form="login" novalidate>
        <h1>登录流程台</h1>
        <p>进入你的流程图工作台</p>
        <label class="field">
          <span class="field-label">账号</span>
          <input class="input" name="username" required maxlength="64" autocomplete="username" placeholder="输入演示账号（如 lin / admin）" autofocus>
        </label>
        <label class="field">
          <span class="field-label">演示密码</span>
          <input class="input" name="password" type="password" required autocomplete="current-password" placeholder="默认密码 demo1234">
        </label>
        <p class="form-error" role="alert" hidden></p>
        <button type="submit" class="btn btn-primary btn-lg" style="width:100%;">登录</button>
        <div class="login-switcher">
          <p class="field-hint">演示密码为 <span class="mono">demo1234</span>，也可以直接选择下方演示身份。</p>
          <div class="demo-pills">
            ${demos
              .map(
                (u) => `<button type="button" class="demo-pill-btn" data-ws-action="demo-login" data-id="${html(u.id)}">
                  <strong>${html(u.name)}</strong>
                  <small>${html(demoRoles[u.id] ?? u.username)}</small>
                </button>`,
              )
              .join("")}
          </div>
        </div>
      </form>
    </main>
  </div>`;

  releaseParticles = mountParticleField(app.querySelector('[data-particle-canvas="login"]'), {
    density: 1.05,
    maxAlpha: 0.78,
    interactive: true,
    ringHalo: true,
  });
}

function standalone(symbol, title, description, button = "") {
  app.innerHTML = `<main class="standalone-shell">
    <div class="standalone-card">
      <span class="empty-orb">${icon(symbol, 22)}</span>
      <h1>${html(title)}</h1>
      <p>${html(description)}</p>
      ${button}
    </div>
  </main>`;
}

function showShared() {
  const valid = updateState((state) => {
    cleanupExpiredSnapshots(state);
    if (!hasPermission(state, null, "diagram.view_shared")) return null;
    const diagram = state.diagrams.find(
      (item) => !item.deletedAt && item.links.some((link) => link.id === route.id),
    );
    const link = diagram?.links.find((item) => item.id === route.id);
    if (!link || linkStatus(link) !== "active") return null;
    const content = link.version === null ? (diagram.versions[0]?.content ?? null) : link.snapshot;
    if (!content) return null;
    link.visits += 1;
    return {
      diagram,
      content,
      readonlyLabel: link.version === null ? "查看最新版" : `固定版本 v${link.version}`,
    };
  });
  if (!valid) {
    standalone("link", "该分享链接已失效", "链接可能已过期或被撤销，请向分享者索取新链接。");
    return;
  }
  app.innerHTML = '<main id="editor-root"></main>';
  releaseEditor = mountEditor(app.firstElementChild, {
    ...context(),
    ...valid,
    account: null,
    mode: "guest",
  });
}

function render() {
  releaseEditor?.();
  releaseEditor = undefined;
  releaseParticles?.();
  releaseParticles = undefined;

  route = currentRoute();
  const fromCollaborations = route.section === "collaborations";
  if (fromCollaborations) {
    history.replaceState(null, "", "#/mine");
    route = currentRoute();
  }
  data = readState();
  const storedId = sessionStorage.getItem(sessionKey);
  const accountId = storedId === null ? "lin" : storedId;
  account = data.accounts.find((item) => item.id === accountId && item.active);
  document.title = "流程台 · 在线流程图管理系统";

  if (route.section === "shared") {
    showShared();
    return;
  }
  if (!account || route.section === "login") {
    renderLogin();
    return;
  }

  const now = Date.now();
  if (data.diagrams.some((d) => d.deletedAt && Date.parse(d.deletedAt) + recycleRetention <= now)) {
    updateState((state) => {
      state.diagrams = state.diagrams.filter(
        (d) => !d.deletedAt || Date.parse(d.deletedAt) + recycleRetention > now,
      );
      cleanupExpiredSnapshots(state);
    });
    data = readState();
  }

  if (route.section === "editor") {
    const diagram = data.diagrams.find((item) => item.id === route.id);
    const access = getAccess(diagram, account);
    if (!access) {
      standalone(
        "lock",
        "无法打开流程图",
        "该流程图可能已删除，或你的账号没有访问权限。",
        '<a class="btn btn-primary" href="#/mine">回到我的图</a>',
      );
      return;
    }
    const canEdit =
      (access === "owner" && allowed("diagram.edit_own")) ||
      (access === "edit" && allowed("diagram.edit_shared"));
    app.innerHTML = '<main id="editor-root"></main>';
    releaseEditor = mountEditor(app.firstElementChild, {
      ...context(),
      diagram,
      mode: canEdit ? "edit" : "view",
    });
    return;
  }

  const folder = route.section === "folder" ? personalFolders().find((item) => item.id === route.id) : null;
  const adminKey = route.id || "accounts";
  const adminPage = route.section === "admin" ? adminPages[adminKey] : null;
  if (route.section === "admin" && !account.roles.includes("Admin")) {
    standalone(
      "shield",
      "无法进入管理后台",
      "当前账号没有管理权限。",
      '<a class="btn btn-primary" href="#/mine">回到我的图</a>',
    );
    return;
  }

  const title = folder?.name ?? adminPage?.[0] ?? pages[route.section] ?? "我的图";
  const accessible = data.diagrams.filter((item) => getAccess(item, account));
  const mine = accessible.filter((item) => item.ownerId === account.id);
  const collaborations = accessible.filter((item) => item.ownerId !== account.id);

  const content = {
    mine: () => workspaceHome(mine, collaborations),
    folder: () =>
      folder
        ? pageHeading(folder.name, "管理此文件夹下的流程图。", createButton(folder.id) + folderActions(folder)) +
          diagramSection(
            mine.filter((item) => item.folderId === folder.id),
            emptyState("folder", "此文件夹暂无流程图", "可以在这里新建图，或从其他位置移入。", createButton(folder.id)),
          )
        : emptyState("folder", "文件夹不存在", "此文件夹可能已被删除。", '<a class="btn btn-primary" href="#/mine">回到我的图</a>'),
    recycle: () => recyclePage(data.diagrams),
    search: () => searchPage(accessible),
    settings: settingsPage,
    admin: () => "",
  };
  const pageContent = Object.hasOwn(content, route.section) ? content[route.section] : content.mine;

  app.innerHTML = `<div class="shell">${sidebar()}${topbar(title)}<main class="workspace">${pageContent()}</main></div>`;

  const heroCanvas = app.querySelector('[data-particle-canvas="hero"]');
  if (heroCanvas) {
    releaseParticles = mountParticleField(heroCanvas, {
      density: 0.9,
      maxAlpha: 0.62,
      interactive: true,
      ringHalo: false,
    });
  }

  if (fromCollaborations) {
    document.querySelector('[data-ws-list="collaborations"]')?.scrollIntoView();
  }
  if (route.section === "admin") {
    mountAdmin(app.querySelector(".workspace"), { ...context(), section: adminKey });
  }
}

function login(id) {
  sessionStorage.setItem(sessionKey, id);
  lists.diagrams.page = 1;
  lists.collaborations.page = 1;
  navigate("mine");
}

app.addEventListener("click", (event) => {
  const control = event.target.closest("[data-ws-action],[data-ws-page],[data-ws-view],[data-ws-toggle]");
  if (!control || control.disabled) return;
  const { wsAction, id, wsPage, wsView, wsToggle } = control.dataset;

  if (wsPage) {
    listFor(control).page = Number(wsPage);
    render();
    return;
  }
  if (wsView) {
    const list = listFor(control);
    list.view = wsView;
    localStorage.setItem(list.storageKey, list.view);
    render();
    return;
  }
  if (wsToggle === "grid") {
    const next = control.getAttribute("aria-checked") !== "true";
    updateState((state) => {
      const user = state.accounts.find((u) => u.id === account.id);
      if (user) user.grid = next;
    });
    render();
    toast("绘图偏好已保存");
    return;
  }

  control.closest("details")?.removeAttribute("open");

  if (wsAction === "demo-login") {
    const target = readState().accounts.find((u) => u.id === id && u.active);
    if (target) {
      login(target.id);
      toast(`已切换身份：${target.name}`);
    }
    return;
  }
  if (wsAction === "switch-account" || wsAction === "sign-out") {
    sessionStorage.setItem(sessionKey, "");
    navigate("login");
    return;
  }
  if (wsAction === "share") {
    openShareDialog(id, context());
    return;
  }
  try {
    runWorkspaceAction(wsAction, id, context());
  } catch (error) {
    toast(error.message);
  }
});

app.addEventListener("submit", (event) => {
  const form = event.target;
  if (form.dataset.wsForm === "search") {
    event.preventDefault();
    const query = new URLSearchParams();
    for (const [key, value] of new FormData(form)) {
      if (String(value).trim()) query.set(key, String(value).trim());
    }
    const err = form.querySelector(".filter-bar-error");
    if (query.get("start") && query.get("end") && query.get("start") > query.get("end")) {
      if (err) {
        err.textContent = "结束日期不能早于起始日期。";
        err.hidden = false;
      }
      form.elements.end?.setAttribute("aria-invalid", "true");
      return;
    }
    if (err) err.hidden = true;
    navigate(query.size ? `search?${query}` : "search");
  }

  if (form.dataset.wsForm === "login") {
    event.preventDefault();
    const fields = new FormData(form);
    const username = String(fields.get("username") ?? "").trim();
    const password = String(fields.get("password") ?? "");
    const hint = form.querySelector(".form-error");
    const user = readState().accounts.find((item) => item.username === username);
    if (!user || !user.active || password !== (user.password ?? "demo1234")) {
      hint.textContent = user && !user.active
        ? "该账号已被停用，请联系系统管理员。"
        : "账号或演示密码不正确，可直接选择下方的演示身份。";
      hint.hidden = false;
      return;
    }
    login(user.id);
    toast(`欢迎回来，${user.name}`);
  }
});

app.addEventListener("change", (event) => {
  const select = event.target;
  if (select.dataset.wsChange === "sort") {
    const list = listFor(select);
    list.sort = select.value;
    list.page = 1;
    render();
  }
});

app.addEventListener("input", (event) => {
  if (event.target.form?.dataset.wsForm === "search") {
    event.target.removeAttribute("aria-invalid");
    const err = event.target.form.querySelector(".filter-bar-error");
    if (err) err.hidden = true;
  }
});

document.addEventListener("click", (event) => {
  for (const opened of app.querySelectorAll(".menu[open]")) {
    if (!opened.contains(event.target)) opened.open = false;
  }
});

window.addEventListener("hashchange", () => {
  lists.diagrams.page = 1;
  lists.collaborations.page = 1;
  window.scrollTo(0, 0);
  render();
});

render();
