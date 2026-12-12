import {
  contentBytes, diagramContent, getAccess, hasPermission, logAction, newId, readState, revokeLinks, updateState,
} from "./store.js";
import { escapeHtml as html, icon } from "./ui.js";

const themes = ["indigo", "teal", "amber", "rose", "blue", "violet"];
const maxFileSize = 5 * 1024 * 1024;

function dialog({ title, fields, submit, danger, perform }) {
  const node = document.createElement("dialog");
  node.className = "workspace-dialog";
  node.setAttribute("aria-labelledby", "workspace-dialog-title");
  node.innerHTML = `<form>
    <div class="dialog-header"><h2 id="workspace-dialog-title">${title}</h2>
      <button type="button" class="icon-button minimal" data-close aria-label="关闭">${icon("close", 19)}</button>
    </div>
    <div class="dialog-fields">${fields}</div><p class="form-error" role="alert" hidden></p>
    <div class="dialog-actions">
      <button type="button" class="button" data-close>取消</button>
      <button type="submit" class="button ${danger ? "danger" : "primary"}">${submit}</button>
    </div>
  </form>`;
  const form = node.querySelector("form");
  const error = form.querySelector(".form-error");
  node.addEventListener("click", event => {
    if (event.target === node || event.target.closest("[data-close]")) node.close();
  });
  node.addEventListener("close", () => node.remove(), { once: true });
  form.addEventListener("input", event => {
    event.target.setCustomValidity?.("");
    error.hidden = true;
  });
  form.addEventListener("submit", async event => {
    event.preventDefault();
    const submitButton = form.querySelector('button[type="submit"]');
    if (submitButton.disabled) return;
    submitButton.disabled = true;
    error.hidden = true;
    try {
      await perform(new FormData(form), node);
      if (node.open) node.close();
    } catch (failure) {
      error.textContent = failure.message;
      error.hidden = false;
    } finally {
      submitButton.disabled = false;
    }
  });
  document.body.append(node);
  node.showModal();
}

function nameField(label, value = "", placeholder = "") {
  return `<label class="field">${label}
    <input type="text" name="name" required maxlength="60" value="${html(value)}" placeholder="${html(placeholder)}" autofocus>
  </label>`;
}

function filledName(fields) {
  const title = fields.get("name").trim();
  if (!title) throw new Error("名称不能为空。");
  return title;
}

function folderField(folders, initial = "") {
  return `<label class="field">归属文件夹<select name="folder">
    <option value="">根目录</option>
    ${folders.map(folder => `<option value="${folder.id}" ${initial === folder.id ? "selected" : ""}>${html(folder.name)}</option>`).join("")}
  </select></label>`;
}

function editState(ctx, permission, operation) {
  return updateState(state => {
    const actor = state.accounts.find(item => item.id === ctx.account.id && item.active);
    if (!actor || (permission && !hasPermission(state, actor, permission))) throw new Error("当前账号没有此操作权限。");
    return operation(state, actor);
  });
}

function validateFolder(state, user, id) {
  if (!id) return null;
  const folder = state.folders.find(item => item.ownerId === user.id && item.id === id);
  if (!folder) throw new Error("该文件夹已不可用。");
  return folder;
}

function validateDiagram(state, id, user, { owner = true, recycled = false } = {}) {
  const diagram = state.diagrams.find(item => item.id === id && Boolean(item.deletedAt) === recycled);
  if (!diagram || (owner ? diagram.ownerId !== user.id : !["owner", "edit"].includes(getAccess(diagram, user)))) {
    throw new Error("该流程图已不可用，或当前账号没有操作权限。");
  }
  return diagram;
}

function finish(ctx, message) {
  ctx.render();
  ctx.toast(message);
}

function addDiagram(state, actor, { title, folderId = null, content, theme }, operation = "新建流程图") {
  const time = new Date().toISOString();
  const diagram = {
    id: newId(), title, theme: theme ?? "indigo",
    ownerId: actor.id, creatorId: actor.id, folderId, createdAt: time, updatedAt: time,
    deletedAt: null, grid: actor.grid, bytes: content ? contentBytes(content) : 0, collaborators: [], links: [],
    versions: content ? [{ number: 1, authorId: actor.id, createdAt: time, content }] : [],
  };
  state.diagrams.unshift(diagram);
  logAction(state, actor.id, operation, title);
  return diagram.id;
}

function createDiagram(ctx, folders, folderId, importing) {
  dialog({
    title: importing ? "导入流程图" : "新建流程图",
    fields: (importing
      ? `<label class="field">选择 .drawio 文件
          <input name="file" type="file" accept=".drawio" required autofocus>
          <span class="field-hint">导入后保留源文件，可以重新下载。</span>
        </label>`
      : nameField("流程图名称", "", "例如 用户注册流程")) + folderField(folders, folderId),
    submit: importing ? "导入" : "创建并打开",
    async perform(fields, node) {
      let content;
      let title;
      if (importing) {
        const file = fields.get("file");
        if (!file.name.toLowerCase().endsWith(".drawio")) throw new Error("请选择 .drawio 文件。");
        if (!file.size || file.size > maxFileSize) throw new Error("请选择大小为 1 字节至 5 MB 的文件。");
        title = file.name.slice(0, -7).trim() || "导入的流程图";
        const bytes = await file.arrayBuffer();
        let xml;
        try {
          xml = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true }).decode(bytes);
        } catch {
          throw new Error("演示导入支持 UTF-8 编码的 .drawio 文件。");
        }
        content = { nodes: [], edges: [], grid: true, xml };
        if (!node.open) return;
      } else title = filledName(fields);
      const id = editState(ctx, "diagram.create", (state, actor) => {
        const folder = validateFolder(state, actor, fields.get("folder"));
        return addDiagram(state, actor, {
          title, folderId: folder?.id, theme: folder?.color, content,
        }, importing ? "导入流程图" : "新建流程图");
      });
      ctx.navigate(`editor/${id}`);
      ctx.toast(importing ? "文件已导入" : "流程图已创建");
    },
  });
}

function upsertFolder(ctx, folder) {
  dialog({
    title: folder ? "重命名文件夹" : "新建文件夹",
    fields: nameField("文件夹名称", folder?.name, "例如 课程作业"),
    submit: folder ? "保存" : "创建",
    perform(fields) {
      const name = filledName(fields);
      editState(ctx, null, (state, actor) => {
        const current = folder ? validateFolder(state, actor, folder.id) : null;
        if (state.folders.some(item => item.ownerId === actor.id && item.id !== current?.id && item.name === name)) {
          throw new Error("已有同名文件夹。");
        }
        if (current) current.name = name;
        else {
          const color = themes[state.folders.filter(item => item.ownerId === actor.id).length % themes.length];
          state.folders.push({ id: newId(), name, ownerId: actor.id, color });
        }
        logAction(state, actor.id, folder ? "重命名文件夹" : "新建文件夹", name);
      });
      finish(ctx, folder ? "文件夹已重命名" : "文件夹已创建");
    },
  });
}

function removeFolder(ctx, folder) {
  dialog({
    title: "删除文件夹",
    fields: `<p class="notice warning">删除「${html(folder.name)}」后，里面的流程图会移至根目录。</p>`,
    submit: "删除文件夹", danger: true,
    perform() {
      editState(ctx, null, (state, actor) => {
        validateFolder(state, actor, folder.id);
        state.folders = state.folders.filter(item => item.id !== folder.id);
        for (const diagram of state.diagrams) if (diagram.folderId === folder.id) diagram.folderId = null;
        logAction(state, actor.id, "删除文件夹", folder.name);
      });
      if (location.hash === `#/folder/${folder.id}`) ctx.navigate("mine");
      else ctx.render();
      ctx.toast("文件夹已删除");
    },
  });
}

function renameDiagram(ctx, diagram) {
  dialog({
    title: "重命名流程图", fields: nameField("流程图名称", diagram.title), submit: "保存",
    perform(fields) {
      const title = filledName(fields);
      editState(ctx, "diagram.edit_own", (state, actor) => {
        const target = validateDiagram(state, diagram.id, actor);
        target.title = title;
        target.updatedAt = new Date().toISOString();
        logAction(state, actor.id, "重命名流程图", title);
      });
      finish(ctx, "名称已更新");
    },
  });
}

function moveDiagram(ctx, diagram, folders) {
  dialog({
    title: "移动流程图", fields: folderField(folders, diagram.folderId), submit: "移动",
    perform(fields) {
      editState(ctx, "diagram.edit_own", (state, actor) => {
        const target = validateDiagram(state, diagram.id, actor);
        target.folderId = validateFolder(state, actor, fields.get("folder"))?.id ?? null;
        logAction(state, actor.id, "移动流程图", target.title);
      });
      finish(ctx, "流程图已移动");
    },
  });
}

function copyDiagram(ctx, diagram, folders) {
  dialog({
    title: "复制流程图",
    fields: nameField("副本名称", `${diagram.title.slice(0, 55)} 副本`) + folderField(folders),
    submit: "创建副本",
    perform(fields) {
      const title = filledName(fields);
      const id = editState(ctx, "diagram.create", (state, actor) => {
        const target = validateDiagram(state, diagram.id, actor, { owner: false });
        const permission = target.ownerId === actor.id ? "diagram.edit_own" : "diagram.edit_shared";
        if (!hasPermission(state, actor, permission)) throw new Error("当前账号没有复制权限。");
        const folder = validateFolder(state, actor, fields.get("folder"));
        return addDiagram(state, actor, {
          title, folderId: folder?.id, theme: target.theme, content: diagramContent(target),
        }, "复制流程图");
      });
      ctx.navigate(`editor/${id}`);
      ctx.toast("已创建私人副本");
    },
  });
}

function recycleDiagram(ctx, diagram) {
  dialog({
    title: "移入回收站",
    fields: `<p class="notice warning">「${html(diagram.title)}」将移入回收站，30 天内可还原。现有分享链接会失效，协作者将暂时无法打开。</p>`,
    submit: "移入回收站", danger: true,
    perform() {
      editState(ctx, "diagram.delete_own", (state, actor) => {
        const target = validateDiagram(state, diagram.id, actor);
        target.deletedAt = new Date().toISOString();
        revokeLinks(target, target.deletedAt);
        logAction(state, actor.id, "移入回收站", target.title);
      });
      finish(ctx, "已移入回收站");
    },
  });
}

function restoreDiagram(ctx, diagram) {
  editState(ctx, "diagram.restore", (state, actor) => {
    const target = validateDiagram(state, diagram.id, actor, { recycled: true });
    target.deletedAt = null;
    logAction(state, actor.id, "还原流程图", target.title);
  });
  finish(ctx, "流程图已还原");
}

function purgeDiagram(ctx, diagram) {
  dialog({
    title: "彻底删除流程图",
    fields: `<p class="notice warning">彻底删除「${html(diagram.title)}」后无法还原。请输入「彻底删除」以确认。</p>
      <label class="field">确认文字<input name="confirmation" required autofocus></label>`,
    submit: "彻底删除", danger: true,
    perform(fields) {
      if (fields.get("confirmation").trim() !== "彻底删除") throw new Error("请输入「彻底删除」。");
      editState(ctx, "diagram.delete_own", (state, actor) => {
        const target = validateDiagram(state, diagram.id, actor, { recycled: true });
        state.diagrams = state.diagrams.filter(item => item.id !== target.id);
        logAction(state, actor.id, "彻底删除流程图", target.title);
      });
      finish(ctx, "流程图已彻底删除");
    },
  });
}

function passwordDialog(ctx) {
  dialog({
    title: "修改密码", submit: "确认修改",
    fields: `<p class="notice">此处用于预览改密流程。请使用演示密码 demo1234。</p>
      <label class="field">当前密码<input type="password" autocomplete="off" name="current" required autofocus></label>
      <label class="field">新密码<input type="password" autocomplete="new-password" name="new" required minlength="8"></label>
      <label class="field">确认新密码<input type="password" autocomplete="new-password" name="confirm" required minlength="8"></label>`,
    perform(fields) {
      if (fields.get("current") !== "demo1234") throw new Error("当前演示密码不正确。");
      if (fields.get("new") !== fields.get("confirm")) throw new Error("两次输入的新密码不一致。");
      ctx.toast("已完成改密演示");
    },
  });
}

export function runWorkspaceAction(command, id, ctx) {
  const state = readState();
  const folders = state.folders.filter(item => item.ownerId === ctx.account.id);
  const folder = folders.find(item => item.id === id);
  const diagram = state.diagrams.find(item => item.id === id);
  const handlers = {
    "new-diagram": () => createDiagram(ctx, folders, id, false),
    "import-diagram": () => createDiagram(ctx, folders, id, true),
    "new-folder": () => upsertFolder(ctx),
    "rename-folder": () => upsertFolder(ctx, folder),
    "remove-folder": () => removeFolder(ctx, folder),
    "rename-diagram": () => renameDiagram(ctx, diagram),
    "move-diagram": () => moveDiagram(ctx, diagram, folders),
    "copy-diagram": () => copyDiagram(ctx, diagram, folders),
    "recycle-diagram": () => recycleDiagram(ctx, diagram),
    "restore-diagram": () => restoreDiagram(ctx, diagram),
    "purge-diagram": () => purgeDiagram(ctx, diagram),
    password: () => passwordDialog(ctx),
  };
  if (id && !diagram && !folder) throw new Error("所选项目已不可用，请刷新后重试。");
  handlers[command]?.();
}
