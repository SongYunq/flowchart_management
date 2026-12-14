import { api, setAccessToken } from "./api.js";
import { escapeHtml as html, icon, openModal, passwordInput } from "./ui.js";

const maxFileSize = 5 * 1024 * 1024;

function nameInput(label, value = "", placeholder = "", maxLen = 100) {
  return `<label class="field">
    <span class="field-label">${html(label)}</span>
    <input class="input" type="text" name="name" required maxlength="${maxLen}" value="${html(value)}" placeholder="${html(placeholder)}" autofocus>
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

function filledName(fields, form, maxLen = 100) {
  const title = String(fields.get("name") ?? "").trim();
  if (!title || title.length > maxLen) {
    form?.elements.name?.setAttribute("aria-invalid", "true");
    form?.elements.name?.focus();
    throw new Error(`名称不能为空，且长度不能超过 ${maxLen} 个字符。`);
  }
  return title;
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
        : nameInput("流程图名称", "", "例如：用户注册流程", 100)) + folderSelect(folders, folderId),
    submitLabel: importing ? "导入并打开" : "创建并进入编辑器",
    async onSubmit(fields, node, form) {
      const selectedFolderId = String(fields.get("folder") ?? "").trim() || null;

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
        const created = await api.importDiagram(file, selectedFolderId);
        if (!node.open) return;
        ctx.toast("文件已导入并创建新图");
        ctx.navigate(`editor/${created.id}`);
      } else {
        const title = filledName(fields, form, 100);
        const created = await api.createDiagram({ title, folderId: selectedFolderId });
        if (!node.open) return;
        ctx.toast("流程图已创建");
        ctx.navigate(`editor/${created.id}`);
      }
    },
  });
}

function upsertFolder(ctx, folder) {
  openModal({
    title: folder ? "重命名文件夹" : "新建文件夹",
    subtitle: folder ? "修改文件夹名称不会影响其中的流程图。" : "使用文件夹归类整理你的个人流程图。",
    body: nameInput("文件夹名称", folder?.name ?? "", "例如：课程作业", 60),
    submitLabel: folder ? "保存名称" : "创建文件夹",
    async onSubmit(fields, _node, form) {
      const name = filledName(fields, form, 60);
      if (folder) {
        await api.updateFolder(folder.id, name, folder.color);
        await ctx.reload();
        ctx.toast("文件夹名称已更新");
      } else {
        await api.createFolder(name);
        await ctx.reload();
        ctx.toast("文件夹已创建");
      }
    },
  });
}

function removeFolder(ctx, folder) {
  openModal({
    title: "删除文件夹",
    body: `<div class="callout callout--warn">${icon("warn", 16)}<span>删除「${html(folder.name)}」后，文件夹内的流程图不会被删除，将自动移至根目录。</span></div>`,
    submitLabel: "确认删除",
    danger: true,
    async onSubmit() {
      await api.deleteFolder(folder.id);
      ctx.toast("文件夹已删除，原流程图已移至根目录");
      if (location.hash === `#/folder/${folder.id}`) {
        ctx.navigate("mine");
      } else {
        await ctx.reload();
      }
    },
  });
}

function renameDiagram(ctx, diagram) {
  openModal({
    title: "重命名流程图",
    body: nameInput("流程图名称", diagram.title, "", 100),
    submitLabel: "保存",
    async onSubmit(fields, _node, form) {
      const title = filledName(fields, form, 100);
      await api.renameDiagram(diagram.id, title);
      await ctx.reload();
      ctx.toast("流程图名称已更新");
    },
  });
}

function moveDiagram(ctx, diagram, folders) {
  openModal({
    title: "移动流程图",
    subtitle: `当前流程图：${diagram.title}`,
    body: folderSelect(folders, diagram.folderId ?? ""),
    submitLabel: "确认移动",
    async onSubmit(fields) {
      const targetFolderId = String(fields.get("folder") ?? "").trim() || null;
      await api.moveDiagramFolder(diagram.id, targetFolderId);
      await ctx.reload();
      ctx.toast("流程图位置已更新");
    },
  });
}

function copyDiagram(ctx, diagram, folders) {
  openModal({
    title: "另存为副本",
    subtitle: "副本归你个人所有，默认为私有，修改副本不会影响原图。",
    body: nameInput("副本名称", `${diagram.title.slice(0, 90)} 副本`, "", 100) + folderSelect(folders, diagram.folderId ?? ""),
    submitLabel: "创建副本",
    async onSubmit(fields, node, form) {
      const title = filledName(fields, form, 100);
      const folderId = String(fields.get("folder") ?? "").trim() || null;
      const created = await api.copyDiagram(diagram.id, { title, folderId });
      if (!node.open) return;
      ctx.toast("已创建个人副本");
      ctx.navigate(`editor/${created.id}`);
    },
  });
}

function recycleDiagram(ctx, diagram) {
  openModal({
    title: "移入回收站",
    body: `<div class="callout callout--warn">${icon("warn", 16)}<span>「${html(diagram.title)}」将移入回收站并保留 30 天。移入后，已生成的分享链接将立即永久失效，协作者暂时无法访问。</span></div>`,
    submitLabel: "移入回收站",
    danger: true,
    async onSubmit() {
      await api.moveToRecycleBin(diagram.id);
      await ctx.reload();
      ctx.toast("流程图已移入回收站");
    },
  });
}

async function restoreDiagram(ctx, diagram) {
  await api.restoreDiagram(diagram.id);
  await ctx.reload();
  ctx.toast("流程图已还原至个人工作台");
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
    async onSubmit(fields, _node, form) {
      const confirmation = String(fields.get("confirmation") ?? "").trim();
      if (confirmation !== "彻底删除") {
        form.elements.confirmation?.setAttribute("aria-invalid", "true");
        form.elements.confirmation?.focus();
        throw new Error("确认文字不匹配，请准确输入「彻底删除」。");
      }
      await api.purgeDiagram(diagram.id, confirmation);
      await ctx.reload();
      ctx.toast("流程图已彻底删除");
    },
  });
}

function passwordDialog(ctx) {
  openModal({
    title: "修改登录密码",
    subtitle: "修改密码后历史登录凭据立即失效，系统将为你自动续期当前会话。",
    body: `<label class="field">
        <span class="field-label">当前密码</span>
        ${passwordInput({ name: "current", autocomplete: "current-password", autofocus: true, placeholder: "输入当前密码" })}
      </label>
      <label class="field">
        <span class="field-label">新密码</span>
        ${passwordInput({ name: "next", autocomplete: "new-password", minlength: 8, maxlength: 64, placeholder: "8 至 64 位字符" })}
      </label>
      <label class="field">
        <span class="field-label">确认新密码</span>
        ${passwordInput({ name: "confirm", autocomplete: "new-password", minlength: 8, maxlength: 64, placeholder: "再次输入新密码" })}
      </label>`,
    submitLabel: "确认修改",
    async onSubmit(fields, _node, form) {
      const current = String(fields.get("current") ?? "");
      const next = String(fields.get("next") ?? "");
      const confirm = String(fields.get("confirm") ?? "");
      if (next.length < 8 || next.length > 64) {
        form.elements.next?.setAttribute("aria-invalid", "true");
        throw new Error("新密码长度须在 8 至 64 位之间。");
      }
      if (next === current) {
        form.elements.next?.setAttribute("aria-invalid", "true");
        throw new Error("新密码不能与当前密码相同。");
      }
      if (next !== confirm) {
        form.elements.confirm?.setAttribute("aria-invalid", "true");
        throw new Error("两次输入的新密码不一致。");
      }
      const refreshed = await api.changePassword(current, next);
      setAccessToken(refreshed.accessToken);
      ctx.toast("密码已更新，原登录凭证已自动失效");
    },
  });
}

export async function runWorkspaceAction(command, id, ctx) {
  const folders = ctx.folders ?? [];
  const folder = folders.find((item) => item.id === id);
  const diagram = ctx.findDiagram?.(id) ?? null;

  const handlers = {
    "new-diagram": () => createDiagram(ctx, folders, id, false),
    "import-diagram": () => createDiagram(ctx, folders, id, true),
    "new-folder": () => upsertFolder(ctx),
    "rename-folder": () => folder && upsertFolder(ctx, folder),
    "remove-folder": () => folder && removeFolder(ctx, folder),
    "rename-diagram": () => diagram && renameDiagram(ctx, diagram),
    "move-diagram": () => diagram && moveDiagram(ctx, diagram, folders),
    "copy-diagram": () => diagram && copyDiagram(ctx, diagram, folders),
    "recycle-diagram": () => diagram && recycleDiagram(ctx, diagram),
    "restore-diagram": () => diagram && restoreDiagram(ctx, diagram),
    "purge-diagram": () => diagram && purgeDiagram(ctx, diagram),
    password: () => passwordDialog(ctx),
  };

  if (
    id &&
    !["new-diagram", "import-diagram", "new-folder", "password"].includes(command) &&
    !diagram &&
    !folder
  ) {
    throw new Error("所选项目已不可用，请刷新页面后重试。");
  }
  await handlers[command]?.();
}
