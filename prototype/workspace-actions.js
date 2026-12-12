import {
  contentBytes,
  diagramContent,
  getAccess,
  hasPermission,
  logAction,
  newId,
  readState,
  revokeLinks,
  updateState,
} from "./store.js";
import { escapeHtml as html, icon, openModal } from "./ui.js";

const folderThemes = ["teal", "cobalt", "amber", "terracotta", "indigo", "slate"];
const maxFileSize = 5 * 1024 * 1024;

function nameInput(label, value = "", placeholder = "") {
  return `<label class="field">
    <span class="field-label">${html(label)}</span>
    <input class="input" type="text" name="name" required maxlength="60" value="${html(value)}" placeholder="${html(placeholder)}" autofocus>
  </label>`;
}

function folderSelect(folders, initial = "") {
  return `<label class="field">
    <span class="field-label">归属文件夹</span>
    <select class="select" name="folder">
      <option value="">根目录（不归属文件夹）</option>
      ${folders
        .map(
          (folder) =>
            `<option value="${html(folder.id)}" ${initial === folder.id ? "selected" : ""}>${html(folder.name)}</option>`,
        )
        .join("")}
    </select>
  </label>`;
}

function filledName(fields, form) {
  const title = String(fields.get("name") ?? "").trim();
  if (!title) {
    form?.elements.name?.setAttribute("aria-invalid", "true");
    form?.elements.name?.focus();
    throw new Error("名称不能为空，请输入有效名称。");
  }
  return title;
}

function editState(ctx, permission, operation) {
  return updateState((state) => {
    const actor = state.accounts.find((item) => item.id === ctx.account.id && item.active);
    if (!actor || (permission && !hasPermission(state, actor, permission))) {
      throw new Error("当前账号没有执行此操作的权限。");
    }
    return operation(state, actor);
  });
}

function validateFolder(state, user, id) {
  if (!id) return null;
  const folder = state.folders.find((item) => item.ownerId === user.id && item.id === id);
  if (!folder) throw new Error("所选文件夹已不存在，请重新选择。");
  return folder;
}

function validateDiagram(state, id, user, { owner = true, recycled = false } = {}) {
  const diagram = state.diagrams.find((item) => item.id === id && Boolean(item.deletedAt) === recycled);
  if (!diagram) throw new Error("目标流程图已不存在，请刷新后重试。");
  if (owner) {
    if (diagram.ownerId !== user.id) throw new Error("仅流程图所有者可执行此操作。");
  } else {
    const access = getAccess(diagram, user);
    if (!["owner", "edit"].includes(access)) throw new Error("当前账号无权操作此流程图。");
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
    id: newId(),
    title,
    theme: theme ?? "teal",
    ownerId: actor.id,
    creatorId: actor.id,
    folderId,
    createdAt: time,
    updatedAt: time,
    deletedAt: null,
    grid: actor.grid,
    bytes: content ? contentBytes(content) : 0,
    collaborators: [],
    links: [],
    versions: content ? [{ number: 1, authorId: actor.id, createdAt: time, content }] : [],
  };
  state.diagrams.unshift(diagram);
  logAction(state, actor.id, operation, title);
  return diagram.id;
}

function createDiagram(ctx, folders, folderId, importing) {
  openModal({
    title: importing ? "导入 .drawio 文件" : "新建流程图",
    subtitle: importing
      ? "原样保存导入的图形文件，并在你的工作台创建一张新的私有流程图。"
      : "新建流程图默认为私有，仅你本人可见。",
    body:
      (importing
        ? `<label class="field">
            <span class="field-label">选择 .drawio 文件</span>
            <input class="input" name="file" type="file" accept=".drawio" required autofocus>
            <span class="field-hint">支持 1 B 至 5 MB 的 UTF-8 编码 .drawio 文件，系统将原样保存其内容。</span>
          </label>`
        : nameInput("流程图名称", "", "例如：用户注册流程")) + folderSelect(folders, folderId),
    submitLabel: importing ? "导入并打开" : "创建并进入编辑器",
    async onSubmit(fields, node, form) {
      let content;
      let title;
      if (importing) {
        const file = fields.get("file");
        if (!file || !file.name) {
          form.elements.file?.setAttribute("aria-invalid", "true");
          throw new Error("请先选择一个 .drawio 文件。");
        }
        if (!file.name.toLowerCase().endsWith(".drawio")) {
          form.elements.file?.setAttribute("aria-invalid", "true");
          throw new Error("仅支持导入 .drawio 后缀的文件。");
        }
        if (!file.size || file.size > maxFileSize) {
          form.elements.file?.setAttribute("aria-invalid", "true");
          throw new Error("文件大小须在 1 字节至 5 MB 之间。");
        }
        title = file.name.slice(0, -7).trim() || "导入的流程图";
        const bytes = await file.arrayBuffer();
        let xml;
        try {
          xml = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true }).decode(bytes);
        } catch {
          throw new Error("无法按 UTF-8 编码读取该文件，请确认文件格式有效。");
        }
        content = { nodes: [], edges: [], grid: true, xml };
        if (!node.open) return;
      } else {
        title = filledName(fields, form);
      }

      const id = editState(ctx, "diagram.create", (state, actor) => {
        const folder = validateFolder(state, actor, fields.get("folder"));
        return addDiagram(
          state,
          actor,
          { title, folderId: folder?.id ?? null, theme: folder?.color, content },
          importing ? "导入流程图" : "新建流程图",
        );
      });
      ctx.navigate(`editor/${id}`);
      ctx.toast(importing ? "文件已导入并创建新图" : "流程图已创建");
    },
  });
}

function upsertFolder(ctx, folder) {
  openModal({
    title: folder ? "重命名文件夹" : "新建文件夹",
    subtitle: folder ? "修改文件夹名称不会影响其中的流程图。" : "使用文件夹归类整理你的个人流程图。",
    body: nameInput("文件夹名称", folder?.name ?? "", "例如：课程作业"),
    submitLabel: folder ? "保存名称" : "创建文件夹",
    onSubmit(fields, _node, form) {
      const name = filledName(fields, form);
      editState(ctx, null, (state, actor) => {
        const current = folder ? validateFolder(state, actor, folder.id) : null;
        if (
          state.folders.some(
            (item) => item.ownerId === actor.id && item.id !== current?.id && item.name === name,
          )
        ) {
          form.elements.name?.setAttribute("aria-invalid", "true");
          throw new Error("已存在同名文件夹，请换一个名称。");
        }
        if (current) {
          current.name = name;
        } else {
          const color = folderThemes[state.folders.filter((item) => item.ownerId === actor.id).length % folderThemes.length];
          state.folders.push({ id: newId(), name, ownerId: actor.id, color });
        }
        logAction(state, actor.id, folder ? "重命名文件夹" : "新建文件夹", name);
      });
      finish(ctx, folder ? "文件夹名称已更新" : "文件夹已创建");
    },
  });
}

function removeFolder(ctx, folder) {
  openModal({
    title: "删除文件夹",
    body: `<div class="callout callout--warn">${icon("warn", 16)}<span>删除「${html(folder.name)}」后，文件夹内的流程图不会被删除，将自动移至根目录。</span></div>`,
    submitLabel: "确认删除",
    danger: true,
    onSubmit() {
      editState(ctx, null, (state, actor) => {
        validateFolder(state, actor, folder.id);
        state.folders = state.folders.filter((item) => item.id !== folder.id);
        for (const diagram of state.diagrams) {
          if (diagram.folderId === folder.id) diagram.folderId = null;
        }
        logAction(state, actor.id, "删除文件夹", folder.name);
      });
      if (location.hash === `#/folder/${folder.id}`) ctx.navigate("mine");
      else ctx.render();
      ctx.toast("文件夹已删除，原流程图已移至根目录");
    },
  });
}

function renameDiagram(ctx, diagram) {
  openModal({
    title: "重命名流程图",
    body: nameInput("流程图名称", diagram.title),
    submitLabel: "保存",
    onSubmit(fields, _node, form) {
      const title = filledName(fields, form);
      editState(ctx, "diagram.edit_own", (state, actor) => {
        const target = validateDiagram(state, diagram.id, actor);
        target.title = title;
        target.updatedAt = new Date().toISOString();
        logAction(state, actor.id, "重命名流程图", title);
      });
      finish(ctx, "流程图名称已更新");
    },
  });
}

function moveDiagram(ctx, diagram, folders) {
  openModal({
    title: "移动流程图",
    subtitle: `当前流程图：${diagram.title}`,
    body: folderSelect(folders, diagram.folderId ?? ""),
    submitLabel: "确认移动",
    onSubmit(fields) {
      editState(ctx, "diagram.edit_own", (state, actor) => {
        const target = validateDiagram(state, diagram.id, actor);
        target.folderId = validateFolder(state, actor, fields.get("folder"))?.id ?? null;
        logAction(state, actor.id, "移动流程图", target.title);
      });
      finish(ctx, "流程图位置已更新");
    },
  });
}

function copyDiagram(ctx, diagram, folders) {
  openModal({
    title: "另存为副本",
    subtitle: "副本归你个人所有，默认为私有，修改副本不会影响原图。",
    body: nameInput("副本名称", `${diagram.title.slice(0, 55)} 副本`) + folderSelect(folders),
    submitLabel: "创建副本",
    onSubmit(fields, _node, form) {
      const title = filledName(fields, form);
      const id = editState(ctx, "diagram.create", (state, actor) => {
        const target = validateDiagram(state, diagram.id, actor, { owner: false });
        const permission = target.ownerId === actor.id ? "diagram.edit_own" : "diagram.edit_shared";
        if (!hasPermission(state, actor, permission)) throw new Error("当前账号没有复制该图的权限。");
        const folder = validateFolder(state, actor, fields.get("folder"));
        return addDiagram(
          state,
          actor,
          {
            title,
            folderId: folder?.id ?? null,
            theme: target.theme,
            content: structuredClone(diagramContent(target)),
          },
          "复制流程图",
        );
      });
      ctx.navigate(`editor/${id}`);
      ctx.toast("已创建个人副本");
    },
  });
}

function recycleDiagram(ctx, diagram) {
  openModal({
    title: "移入回收站",
    body: `<div class="callout callout--warn">${icon("warn", 16)}<span>「${html(diagram.title)}」将移入回收站并保留 30 天。移入后，已生成的分享链接将立即永久失效，协作者暂时无法访问。</span></div>`,
    submitLabel: "移入回收站",
    danger: true,
    onSubmit() {
      editState(ctx, "diagram.delete_own", (state, actor) => {
        const target = validateDiagram(state, diagram.id, actor);
        target.deletedAt = new Date().toISOString();
        revokeLinks(target, target.deletedAt);
        logAction(state, actor.id, "移入回收站", target.title);
      });
      finish(ctx, "流程图已移入回收站");
    },
  });
}

function restoreDiagram(ctx, diagram) {
  editState(ctx, "diagram.restore", (state, actor) => {
    const target = validateDiagram(state, diagram.id, actor, { recycled: true });
    target.deletedAt = null;
    logAction(state, actor.id, "还原流程图", target.title);
  });
  finish(ctx, "流程图已还原至个人工作台");
}

function purgeDiagram(ctx, diagram) {
  openModal({
    title: "彻底删除流程图",
    body: `<div class="callout callout--danger">${icon("warn", 16)}<span>彻底删除「${html(diagram.title)}」后将永久清除且无法还原。</span></div>
      <label class="field">
        <span class="field-label">请输入「彻底删除」以确认操作</span>
        <input class="input" name="confirmation" required placeholder="彻底删除" autofocus>
      </label>`,
    submitLabel: "永久删除",
    danger: true,
    onSubmit(fields, _node, form) {
      if (String(fields.get("confirmation") ?? "").trim() !== "彻底删除") {
        form.elements.confirmation?.setAttribute("aria-invalid", "true");
        form.elements.confirmation?.focus();
        throw new Error("确认文字不匹配，请准确输入「彻底删除」。");
      }
      editState(ctx, "diagram.delete_own", (state, actor) => {
        const target = validateDiagram(state, diagram.id, actor, { recycled: true });
        state.diagrams = state.diagrams.filter((item) => item.id !== target.id);
        logAction(state, actor.id, "彻底删除流程图", target.title);
      });
      finish(ctx, "流程图已彻底删除");
    },
  });
}

function passwordDialog(ctx) {
  openModal({
    title: "修改登录密码",
    subtitle: "修改后请使用新密码登录。演示账号初始密码为 demo1234。",
    body: `<label class="field">
        <span class="field-label">当前密码</span>
        <input class="input" type="password" name="current" autocomplete="current-password" required autofocus placeholder="输入当前密码">
      </label>
      <label class="field">
        <span class="field-label">新密码</span>
        <input class="input" type="password" name="next" autocomplete="new-password" required minlength="8" placeholder="至少 8 位字符">
      </label>
      <label class="field">
        <span class="field-label">确认新密码</span>
        <input class="input" type="password" name="confirm" autocomplete="new-password" required minlength="8" placeholder="再次输入新密码">
      </label>`,
    submitLabel: "确认修改",
    onSubmit(fields, _node, form) {
      const current = String(fields.get("current") ?? "");
      const next = String(fields.get("next") ?? "");
      const confirm = String(fields.get("confirm") ?? "");
      if (next.length < 8) {
        form.elements.next?.setAttribute("aria-invalid", "true");
        throw new Error("新密码长度不得少于 8 位。");
      }
      if (next !== confirm) {
        form.elements.confirm?.setAttribute("aria-invalid", "true");
        throw new Error("两次输入的新密码不一致。");
      }
      editState(ctx, null, (state, actor) => {
        const expected = actor.password ?? "demo1234";
        if (current !== expected) {
          form.elements.current?.setAttribute("aria-invalid", "true");
          throw new Error("当前密码不正确。");
        }
        actor.password = next;
        logAction(state, actor.id, "修改密码", actor.username);
      });
      ctx.toast("密码已更新，下次登录请使用新密码");
    },
  });
}

export function runWorkspaceAction(command, id, ctx) {
  const state = readState();
  const folders = state.folders.filter((item) => item.ownerId === ctx.account.id);
  const folder = folders.find((item) => item.id === id);
  const diagram = state.diagrams.find((item) => item.id === id);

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

  if (id && !diagram && !folder) {
    throw new Error("所选项目已不可用，请刷新页面后重试。");
  }
  handlers[command]?.();
}
