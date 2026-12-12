import { mountAdmin } from "./admin.js";
import { mountEditor, openShareDialog, renderDiagramPreview } from "./editor.js";
import { diagramContent, getAccess, hasPermission, readState, updateState } from "./store.js";
import { escapeHtml as html, icon, shortDate, timestamp } from "./ui.js";
import { runWorkspaceAction } from "./workspace-actions.js";

const app = document.querySelector("#app");
const sessionKey = "diagram-prototype-account";
const viewKey = "diagram-prototype-view";
const pageSize = 8;
const recycleRetention = 30 * 24 * 60 * 60 * 1000;
const pages = {
  mine: "我的图", recycle: "回收站",
  search: "搜索流程图", settings: "个人设置",
};
const adminPages = {
  accounts: ["用户管理", "users", "admin.user_manage"],
  roles: ["角色权限", "shield", "admin.user_manage"],
  metadata: ["图文档信息", "files", "admin.metadata_view"],
  logs: ["操作日志", "activity", "admin.log_view"],
};

let data;
let account;
let route;
let releaseEditor;

function listState(storageKey) {
  const view = localStorage.getItem(storageKey) === "list" ? "list" : "grid";
  return { page: 1, sort: "updated", view, storageKey };
}

const lists = {
  diagrams: listState(viewKey),
  collaborations: listState(viewKey + "-collaborations"),
};

function listFor(control) {
  return lists[control.closest("[data-ws-list]")?.dataset.wsList] ?? lists.diagrams;
}

function currentRoute() {
  const [path, query] = location.hash.slice(2).split("?");
  const [section = "mine", id = ""] = (path || "mine").split("/");
  return { section, id, query: new URLSearchParams(query) };
}

function navigate(path) {
  const hash = "#/" + path;
  if (location.hash === hash) return;
  location.hash = hash;
}

function toast(message) {
  const item = document.createElement("div");
  item.className = "toast";
  item.innerHTML = icon("check", 17) + html(message);
  document.querySelector("#notifications").append(item);
  setTimeout(() => item.remove(), 3600);
}

function context() {
  return { account, navigate, toast, render };
}

function brand(href = "#/mine") {
  return `<a class="brand" href="${href}"><span class="brand-mark">${icon("logo", 23)}</span><span>流程台</span></a>`;
}

function heroGraphic() {
  return `<div class="hero-art" aria-hidden="true"></div><div class="hero-graphic" aria-hidden="true">
  <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 400 166" fill="none">
    <path d="M7 84h31m71 0h45m58 0h30a8 8 0 0 0 8-8V50a8 8 0 0 1 8-8h36m-82 42h30a8 8 0 0 1 8 8v26a8 8 0 0 0 8 8h36m75-84h20m-20 84h20" stroke="#998fe0" stroke-width="2"/>
    <path d="m147 79 7 5-7 5m140-52 7 5-7 5m0 74 7 5-7 5" stroke="#998fe0" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/>
    <circle cx="7" cy="84" r="4" fill="#b2aaed"/><circle cx="390" cy="42" r="4" fill="#a49ae8"/><circle cx="390" cy="126" r="4" fill="#a49ae8"/>
    <rect x="38" y="64" width="72" height="40" rx="20" fill="#fafaff" stroke="#b1a8ec" stroke-width="1.5"/>
    <path d="m178 52 32 29a4 4 0 0 1 0 6l-32 29a4 4 0 0 1-5 0l-32-29a4 4 0 0 1 0-6l32-29a4 4 0 0 1 5 0Z" fill="#7063e0" stroke="#6052d0" stroke-width="1.5" transform="translate(10)"/>
    <rect x="295" y="22" width="74" height="40" rx="9" fill="#fafaff" stroke="#b1a8ec" stroke-width="1.5"/>
    <rect x="295" y="106" width="74" height="40" rx="9" fill="#f8f7ff" stroke="#b1a8ec" stroke-width="1.5"/>
    <g font-size="12" text-anchor="middle" dominant-baseline="middle" font-family="inherit" font-weight="650" fill="#5c50b1">
      <text x="74" y="85">发起</text><text x="185" y="85" fill="white">审核</text>
      <text x="332" y="43">通过</text><text x="332" y="127">退回</text>
    </g>
  </svg></div>`;
}

function navEntry(path, label, symbol, active = false, folder = false) {
  return `<a class="nav-entry" href="#/${path}" ${active ? 'aria-current="page"' : ""}>
    <span class="${folder ? "subnav-icon" : ""}">${icon(symbol, 17)}</span><span>${html(label)}</span></a>`;
}

function action(actionName, label, symbol, id = "", className = "") {
  return `<button type="button" class="${className}" data-ws-action="${actionName}" data-id="${html(id)}">${symbol ? icon(symbol, 16) : ""}${label}</button>`;
}

function menu(label, entries) {
  if (!entries.length) return "";
  return `<details class="menu">
    <summary class="icon-button minimal" aria-label="${html(label)}" title="${html(label)}">${icon("more", 19)}</summary>
    <div class="action-menu">${entries.join("")}</div>
  </details>`;
}

function personalFolders() {
  return data.folders.filter(folder => folder.ownerId === account.id);
}

function allowed(key) {
  return hasPermission(data, account, key);
}

function sidebar() {
  const inAdmin = route.section === "admin";
  const userNav = [
    navEntry("mine", "我的图", "files", route.section === "mine"),
    navEntry("recycle", "回收站", "trash", route.section === "recycle"),
  ].join("");
  const folderLinks = personalFolders().map(folder =>
    navEntry("folder/" + folder.id, folder.name, "folder", route.section === "folder" && route.id === folder.id, true)).join("");
  const enabledAdminPages = Object.entries(adminPages).filter(([, [, , permission]]) => allowed(permission));
  const adminNav = enabledAdminPages.map(([key, [label, symbol]]) =>
    navEntry(`admin/${key}`, label, symbol, route.id === key)).join("");
  const switchLink = inAdmin ? navEntry("mine", "个人工作台", "flow") :
    account.roles.includes("Admin") && enabledAdminPages.length ? navEntry(`admin/${enabledAdminPages[0][0]}`, "管理后台", "shield") : "";
  return `<aside class="sidebar">${brand()}
    <nav class="side-nav" aria-label="${inAdmin ? "管理后台" : "个人工作台"}">
      ${inAdmin ? `<div class="nav-heading">管理后台</div>${adminNav}` : `
        <div class="nav-heading">个人工作台</div>${userNav}
        <div class="nav-heading folders-heading">我的文件夹
          <button type="button" data-ws-action="new-folder" class="nav-icon" aria-label="新建文件夹" title="新建文件夹">${icon("plus", 16)}</button>
        </div>${folderLinks}`}
    </nav>
    <div class="side-bottom">
      ${switchLink}
      ${navEntry("settings", "个人设置", "settings", route.section === "settings")}
      <details class="menu side-account">
        <summary aria-label="账号菜单">
          <span class="avatar">${html(account.name.slice(0, 1))}</span>
          <span class="account-info"><strong>${html(account.name)}</strong><small>演示账号</small></span>${icon("down", 15)}
        </summary>
        <div class="action-menu">
          ${action("switch-account", "切换演示账号", "switch")}
          ${action("sign-out", "退出登录", "logout")}
        </div>
      </details>
    </div>
  </aside>`;
}

function topbar(title) {
  const inAdmin = route.section === "admin";
  const adminStart = Object.keys(adminPages).find(section => allowed(adminPages[section][2]));
  const startPage = inAdmin && adminStart ? `admin/${adminStart}` : "mine";
  return `<header class="topbar">
    <nav class="breadcrumb" aria-label="当前位置">
      <a href="#/${startPage}">${inAdmin ? "管理后台" : "工作台"}</a>${icon("chevron", 14)}<span aria-current="page">${html(title)}</span>
    </nav>
    ${inAdmin ? "" : `<form class="top-search" data-ws-form="search">
      ${icon("search", 17)}
      <input type="search" name="title" aria-label="全局搜索流程图" placeholder="搜索流程图" value="${html(route.query.get("title"))}" maxlength="100">
      <button type="submit" aria-label="搜索" title="搜索">${icon("arrow", 16)}</button>
    </form>`}
  </header>`;
}

function folderCard(folder, mine) {
  const count = mine.filter(diagram => diagram.folderId === folder.id).length;
  return `<article class="folder-card">
    <a href="#/folder/${folder.id}"><span class="folder-icon tone-${folder.color}">${icon("folder", 21)}</span>
    <span class="folder-label"><strong>${html(folder.name)}</strong><small>${count} 张图</small></span></a>
    ${folderActions(folder)}
  </article>`;
}

function folderActions(folder) {
  return menu(folder.name + "操作", [
    action("rename-folder", "重命名", "edit", folder.id),
    action("remove-folder", "删除文件夹", "trash", folder.id, "destructive"),
  ]);
}

function diagramActions(diagram) {
  const access = getAccess(diagram, account);
  const owner = access === "owner";
  const canEdit = owner ? allowed("diagram.edit_own") : access === "edit" && allowed("diagram.edit_shared");
  const entries = [];
  if (owner && canEdit) {
    entries.push(action("rename-diagram", "重命名", "edit", diagram.id), action("move-diagram", "移动到文件夹", "folder", diagram.id));
  }
  if (canEdit && allowed("diagram.create")) entries.push(action("copy-diagram", "复制", "copy", diagram.id));
  if (owner && (allowed("diagram.share") || allowed("diagram.transfer"))) entries.push(action("share", "分享与协作者", "link", diagram.id));
  if (owner && allowed("diagram.delete_own")) entries.push(action("recycle-diagram", "移入回收站", "trash", diagram.id, "destructive"));
  return menu(diagram.title + "操作", entries);
}

function diagramLocation(diagram) {
  if (diagram.ownerId !== account.id) {
    const owner = data.accounts.find(user => user.id === diagram.ownerId);
    return `${owner?.name ?? "未知用户"} · ${getAccess(diagram, account) === "edit" && allowed("diagram.edit_shared") ? "可编辑" : "仅查看"}`;
  }
  return data.folders.find(folder => folder.id === diagram.folderId)?.name ?? "根目录";
}

function diagramCard(diagram) {
  const content = diagramContent(diagram);
  const cover = content.nodes.length ? renderDiagramPreview(content, diagram.theme, { compact: true })
    : `<span class="diagram-placeholder">${icon("flow", 30)}</span>`;
  const href = `#/editor/${diagram.id}`;
  return `<article class="diagram-card">
    <a class="diagram-cover tone-${diagram.theme}" href="${href}" aria-label="打开${html(diagram.title)}">
      ${cover}<span class="cover-open">${icon("arrow", 16)}</span>
    </a>
    <div class="diagram-caption"><a class="diagram-label" href="${href}">
      <strong>${html(diagram.title)}</strong><small>${html(diagramLocation(diagram))} · ${shortDate(diagram.updatedAt)}</small>
    </a>${diagramActions(diagram)}</div>
  </article>`;
}

function diagramTable(diagrams) {
  return `<div class="table-wrap"><table class="file-table"><thead><tr>
    <th scope="col">名称</th><th scope="col">位置 / 协作权限</th><th scope="col">更新时间</th><th scope="col">操作</th>
  </tr></thead><tbody>${diagrams.map(diagram => `<tr>
    <td><a href="#/editor/${diagram.id}" class="table-title">${icon("flow", 16)}<span>${html(diagram.title)}</span></a></td>
    <td>${html(diagramLocation(diagram))}</td><td>${timestamp(diagram.updatedAt)}</td><td>${diagramActions(diagram) || "—"}</td>
  </tr>`).join("")}</tbody></table></div>`;
}

function emptyState(symbol, title, description, extra = "") {
  return `<div class="empty-state">
    <span class="empty-icon" aria-hidden="true">${icon(symbol, 24)}</span>
    <h2>${title}</h2><p>${description}</p>${extra}
  </div>`;
}

function pagination(items, list) {
  const last = Math.max(1, Math.ceil(items.length / pageSize));
  list.page = Math.min(list.page, last);
  const { page } = list;
  return `<nav class="pagination" aria-label="分页">
    <span>共 ${items.length} 项</span>
    <div><button class="icon-button" type="button" data-ws-page="${page - 1}" aria-label="上一页" ${page === 1 ? "disabled" : ""}>${icon("left", 15)}</button>
    ${Array.from({ length: last }, (_, index) => `
      <button class="icon-button" type="button" data-ws-page="${index + 1}" aria-label="第 ${index + 1} 页" ${index + 1 === page ? 'aria-current="page"' : ""}>${index + 1}</button>`).join("")}
    <button class="icon-button" type="button" data-ws-page="${page + 1}" aria-label="下一页" ${page === last ? "disabled" : ""}>${icon("chevron", 15)}</button></div>
  </nav>`;
}

function diagramSection(diagrams, empty, { heading = "流程图", listName = "diagrams", paginated = true } = {}) {
  const list = lists[listName];
  const criteria = {
    updated: (a, b) => b.updatedAt.localeCompare(a.updatedAt),
    created: (a, b) => b.createdAt.localeCompare(a.createdAt),
    name: (a, b) => a.title.localeCompare(b.title, "zh-CN"),
  };
  const paginationHtml = paginated ? pagination(diagrams, list) : "";
  const { page, sort, view } = list;
  const sorted = [...diagrams].sort(criteria[sort]);
  const shown = paginated ? sorted.slice((page - 1) * pageSize, page * pageSize) : sorted;
  return `<section class="section" data-ws-list="${listName}" aria-labelledby="${listName}-heading">
    <div class="section-head"><h2 id="${listName}-heading">${heading}<span class="section-count" aria-hidden="true">${diagrams.length}</span></h2>
      <div class="toolbar">
        <label class="button sort-control">${icon("sort", 16)}
          <select name="sort" data-ws-change="sort" aria-label="排序方式">
            <option value="updated" ${sort === "updated" ? "selected" : ""}>最近更新</option>
            <option value="created" ${sort === "created" ? "selected" : ""}>最近创建</option>
            <option value="name" ${sort === "name" ? "selected" : ""}>按名称</option>
          </select>
        </label>
        <div class="view-toggle" aria-label="视图方式">
          <button type="button" aria-pressed="${view === "grid"}" aria-label="网格视图" title="网格视图" data-ws-view="grid">${icon("grid", 16)}</button>
          <button type="button" aria-pressed="${view === "list"}" aria-label="列表视图" title="列表视图" data-ws-view="list">${icon("list", 16)}</button>
        </div>
      </div>
    </div>
    ${shown.length ? (view === "grid" ? `<div class="diagram-grid">${shown.map(diagramCard).join("")}</div>` : diagramTable(shown)) + paginationHtml : empty}
  </section>`;
}

function heading(title, description, buttons = "") {
  return `<div class="page-head"><div><h1>${html(title)}</h1><p>${description}</p></div><div class="button-group">${buttons}</div></div>`;
}

function createButton(folderId = "") {
  return allowed("diagram.create") ? action("new-diagram", "新建流程图", "plus", folderId, "button primary") : "";
}

function workspaceHome(mine, collaborations) {
  const folders = personalFolders();
  const importButton = allowed("diagram.create") ? action("import-diagram", "导入 .drawio", "upload", "", "button") : "";
  return `<section class="home-hero">
    ${heroGraphic()}
    <div class="hero-content"><h1>我的图</h1><p>创建、整理和分享你的流程图</p>
      <div class="hero-actions">${createButton()}${importButton}</div>
    </div>
  </section>
  <section class="section">
    <div class="section-head"><h2>文件夹</h2>${action("new-folder", "新建文件夹", "folderPlus", "", "button quiet")}</div>
    ${folders.length ? `<div class="folders">${folders.map(folder => folderCard(folder, mine)).join("")}</div>`
    : emptyState("folder", "还没有文件夹", "新建文件夹来整理流程图。")}
  </section>
  ${diagramSection(mine, emptyState("flow", "还没有流程图", "新建或导入一张图开始使用。", createButton()), { paginated: false })}
  ${diagramSection(collaborations, emptyState("users", "还没有协作流程图", "其他用户授权后，相关流程图会出现在这里。"), {
    heading: "我的协作", listName: "collaborations", paginated: false,
  })}`;
}

function recyclePage(diagrams) {
  const recycled = diagrams.filter(diagram => diagram.deletedAt && diagram.ownerId === account.id)
    .sort((a, b) => b.deletedAt.localeCompare(a.deletedAt));
  const pager = pagination(recycled, lists.diagrams);
  const { page } = lists.diagrams;
  const shown = recycled.slice((page - 1) * pageSize, page * pageSize);
  return heading("回收站", "已删除的流程图保留 30 天，期间可以还原。") +
    (shown.length ? `<div class="table-wrap"><table class="file-table recycled-table"><thead><tr>
      <th scope="col">名称</th><th scope="col">移入时间</th><th scope="col">剩余天数</th><th scope="col">处理</th>
    </tr></thead><tbody>${shown.map(diagram => `<tr>
      <td><span class="table-title">${icon("files", 16)}<span>${html(diagram.title)}</span></span></td>
      <td>${timestamp(diagram.deletedAt)}</td><td>${Math.max(0, Math.ceil((Date.parse(diagram.deletedAt) + recycleRetention - Date.now()) / 86400000))} 天</td>
      <td>${allowed("diagram.restore") ? action("restore-diagram", "还原", "restore", diagram.id, "button quiet") : ""}
      ${allowed("diagram.delete_own") ? action("purge-diagram", "彻底删除", "", diagram.id, "button quiet destructive") : ""}</td>
    </tr>`).join("")}</tbody></table></div>${pager}`
    : emptyState("trash", "回收站为空", "移除的流程图会出现在这里。"));
}

function searchPage(items) {
  const title = route.query.get("title") ?? "";
  const folder = route.query.get("folder") ?? "";
  const start = route.query.get("start") ?? "";
  const end = route.query.get("end") ?? "";
  const results = items.filter(diagram => {
    const matchesTitle = diagram.title.toLowerCase().includes(title.toLowerCase());
    const matchesFolder = !folder || (folder === "root" ? !diagram.folderId : diagram.folderId === folder);
    const time = timestamp(diagram.createdAt).slice(0, 10);
    return matchesTitle && matchesFolder && (!start || time >= start) && (!end || time <= end);
  });
  const locations = data.folders.filter(item => item.ownerId === account.id || items.some(diagram => diagram.folderId === item.id));
  return `${heading("搜索流程图", "搜索你拥有或参与协作的流程图。")}
    <form class="filter-panel" data-ws-form="search">
      <label class="field">标题<input type="search" name="title" value="${html(title)}" placeholder="输入关键字" maxlength="100"></label>
      <label class="field">所属文件夹<select name="folder">
        <option value="">全部文件夹</option><option value="root" ${folder === "root" ? "selected" : ""}>根目录</option>
        ${locations.map(item => `<option value="${item.id}" ${folder === item.id ? "selected" : ""}>${html(item.name)}</option>`).join("")}
      </select></label>
      <label class="field">创建起始日期<input type="date" name="start" value="${html(start)}"></label>
      <label class="field">创建结束日期<input type="date" name="end" value="${html(end)}"></label>
      <div class="button-group"><button type="submit" class="button primary">筛选</button><a class="button" href="#/search">重置</a></div>
    </form>
    ${diagramSection(results, emptyState("search", "没有找到匹配的流程图", "试试更换关键字或调整筛选条件。"), { heading: "搜索结果" })}`;
}

function settingsPage() {
  return `${heading("个人设置", "调整绘图偏好与账号设置。")}
    <section class="settings-panel"><h2>绘图偏好</h2>
      <label class="settings-row"><span><strong>新建流程图时显示网格</strong><p>此设置应用于之后新建的流程图。</p></span>
      <input type="checkbox" role="switch" data-ws-change="grid" ${account.grid ? "checked" : ""}></label>
    </section>
    <section class="settings-panel"><h2>账号设置</h2>
      <div class="settings-row"><span><strong>${html(account.name)}</strong><p>账号 ${html(account.username)}</p></span>
      ${action("password", "修改密码", "lock", "", "button")}</div>
    </section>`;
}

function renderLogin() {
  const demos = ["lin", "chen", "zhou", "admin"].map(id => data.accounts.find(user => user.id === id)).filter(user => user?.active);
  app.innerHTML = `<div class="login-page">
    <div class="login-art">${brand("#/login")}${heroGraphic()}<p class="login-art-note">从第一张流程图开始</p></div>
    <main class="login-main">
      <form class="login-form" data-ws-form="login">
        <h1>登录流程台</h1><p>进入你的流程图工作台</p>
        <label class="field">账号<input name="username" required maxlength="64" autocomplete="username" placeholder="输入演示账号"></label>
        <label class="field">演示密码<input name="password" type="password" required autocomplete="current-password" placeholder="输入演示密码"></label>
        <p class="form-error" role="alert" hidden></p>
        <button type="submit" class="button primary">登录</button>
        <div class="login-switcher">
          <p class="field-hint">演示密码为 demo1234，也可以直接选择演示身份。</p>
          <div class="demo-buttons">${demos.map(user => action("demo-login", html(user.name), "", user.id, "button")).join("")}</div>
        </div>
      </form>
    </main>
  </div>`;
}

function standalone(symbol, title, description, button = "") {
  app.innerHTML = `<main class="standalone-state">${emptyState(symbol, title, description, button)}</main>`;
}

function showShared() {
  const valid = updateState(state => {
    if (!hasPermission(state, null, "diagram.view_shared")) return null;
    const diagram = state.diagrams.find(item => !item.deletedAt && item.links.some(link => link.id === route.id));
    const link = diagram?.links.find(item => item.id === route.id);
    if (!link || link.revokedAt || (link.expiresAt && Date.parse(link.expiresAt) <= Date.now())) return null;
    const content = link.version === null ? (diagram.versions[0]?.content ?? null) : link.snapshot;
    if (!content) return null;
    link.visits += 1;
    return { diagram, content, readonlyLabel: link.version === null ? "查看最新版" : `固定版本 v${link.version}` };
  });
  if (!valid) {
    standalone("link", "该分享链接已失效", "链接可能已过期或被撤销，请向分享者索取新链接。");
    return;
  }
  app.innerHTML = '<main id="editor-root"></main>';
  releaseEditor = mountEditor(app.firstElementChild, { ...context(), ...valid, account: null, mode: "guest" });
}

function render() {
  releaseEditor?.();
  releaseEditor = undefined;
  route = currentRoute();
  const fromCollaborations = route.section === "collaborations";
  if (fromCollaborations) {
    history.replaceState(null, "", "#/mine");
    route = currentRoute();
  }
  data = readState();
  const accountId = sessionStorage.getItem(sessionKey) ?? "lin";
  account = data.accounts.find(item => item.id === accountId && item.active);
  document.title = "流程台 · 在线流程图管理系统";

  if (route.section === "shared") {
    showShared();
    return;
  }
  if (!account || route.section === "login") {
    renderLogin();
    return;
  }
  if (data.diagrams.some(diagram => diagram.deletedAt && Date.parse(diagram.deletedAt) + recycleRetention <= Date.now())) {
    updateState(state => {
      state.diagrams = state.diagrams.filter(diagram => !diagram.deletedAt || Date.parse(diagram.deletedAt) + recycleRetention > Date.now());
    });
    data = readState();
  }
  if (route.section === "editor") {
    const diagram = data.diagrams.find(item => item.id === route.id);
    const access = getAccess(diagram, account);
    if (!access) {
      standalone("lock", "无法打开流程图", "该流程图可能已删除，或你的账号没有访问权限。", '<a class="button" href="#/mine">回到我的图</a>');
      return;
    }
    const canEdit = (access === "owner" && allowed("diagram.edit_own")) || (access === "edit" && allowed("diagram.edit_shared"));
    app.innerHTML = '<main id="editor-root"></main>';
    releaseEditor = mountEditor(app.firstElementChild, { ...context(), diagram, mode: canEdit ? "edit" : "view" });
    return;
  }

  const folder = route.section === "folder" ? personalFolders().find(item => item.id === route.id) : null;
  const adminPage = route.section === "admin" ? adminPages[route.id] : null;
  if (route.section === "admin" && !account.roles.includes("Admin")) {
    standalone("shield", "无法进入管理后台", "当前账号没有管理权限。", '<a class="button" href="#/mine">回到我的图</a>');
    return;
  }
  const title = folder?.name ?? adminPage?.[0] ?? pages[route.section] ?? "我的图";
  const accessible = data.diagrams.filter(item => getAccess(item, account));
  const mine = accessible.filter(item => item.ownerId === account.id);
  const collaborations = accessible.filter(item => item.ownerId !== account.id);
  const content = {
    mine: () => workspaceHome(mine, collaborations),
    folder: () => folder ? heading(folder.name, "管理此文件夹下的流程图。", createButton(folder.id) + folderActions(folder)) +
      diagramSection(mine.filter(item => item.folderId === folder.id), emptyState("folder", "此文件夹暂无流程图", "可以在这里新建图，或从其他位置移入。", createButton(folder.id)))
      : emptyState("folder", "文件夹不存在", "此文件夹可能已被删除。", '<a class="button" href="#/mine">回到我的图</a>'),
    recycle: () => recyclePage(data.diagrams),
    search: () => searchPage(accessible),
    settings: settingsPage,
    admin: () => "",
  };
  const pageContent = Object.hasOwn(content, route.section) ? content[route.section] : content.mine;
  app.innerHTML = `<div class="shell">${sidebar()}${topbar(title)}<main class="workspace">${pageContent()}</main></div>`;
  if (fromCollaborations) document.querySelector('[data-ws-list="collaborations"]').scrollIntoView();
  if (route.section === "admin") mountAdmin(app.querySelector("main"), { ...context(), section: route.id || "accounts" });
}

function login(id) {
  sessionStorage.setItem(sessionKey, id);
  if (route.section === "mine") render();
  else navigate("mine");
}

app.addEventListener("click", event => {
  const control = event.target.closest("[data-ws-action],[data-ws-page],[data-ws-view]");
  if (!control || control.disabled) return;
  const { wsAction, id, wsPage, wsView } = control.dataset;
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
  control.closest("details")?.removeAttribute("open");
  if (wsAction === "demo-login") {
    if (readState().accounts.some(user => user.id === id && user.active)) login(id);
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

app.addEventListener("submit", event => {
  const form = event.target;
  if (form.dataset.wsForm === "search") {
    event.preventDefault();
    const query = new URLSearchParams();
    for (const [key, value] of new FormData(form)) {
      if (value.trim()) query.set(key, value.trim());
    }
    if (query.get("start") && query.get("end") && query.get("start") > query.get("end")) {
      const end = form.elements.end;
      end.setCustomValidity("结束日期不能早于起始日期。");
      end.reportValidity();
      return;
    }
    const next = query.size ? `search?${query}` : "search";
    navigate(next);
  }
  if (form.dataset.wsForm === "login") {
    event.preventDefault();
    const fields = new FormData(form);
    const user = data.accounts.find(item => item.username === fields.get("username").trim() && item.active);
    if (user && fields.get("password") === "demo1234") {
      login(user.id);
      return;
    }
    const hint = form.querySelector(".form-error");
    hint.textContent = "账号或演示密码不正确，可直接选择下方的演示身份。";
    hint.hidden = false;
  }
});

app.addEventListener("change", event => {
  const select = event.target;
  if (select.dataset.wsChange === "sort") {
    const list = listFor(select);
    list.sort = select.value;
    list.page = 1;
    render();
  }
  if (select.dataset.wsChange === "grid") {
    updateState(state => {
      state.accounts.find(item => item.id === account.id).grid = select.checked;
    });
    toast("绘图偏好已保存");
  }
});

app.addEventListener("input", event => {
  if (event.target.form?.dataset.wsForm === "search" && event.target.type === "date") {
    event.target.form.elements.end.setCustomValidity("");
  }
});

document.addEventListener("click", event => {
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
