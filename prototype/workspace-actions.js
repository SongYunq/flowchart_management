import { api, setAccessToken } from "./api.js";
import { clearFormErrors, escapeHtml as html, icon, openModal, passwordInput, setFieldError } from "./ui.js";

const maxFileSize = 5 * 1024 * 1024;

function nameInput(label, value = "", placeholder = "", maxLen = 100, autoFocus = true) {
  return `<label class="field">
    <span class="field-label">${html(label)}</span>
    <input class="input" type="text" name="name" required maxlength="${maxLen}" value="${html(value)}" placeholder="${html(placeholder)}"${autoFocus ? " autofocus" : ""}>
  </label>`;
}

function folderOptionsHtml(folders, initial = "") {
  return (
    `<option value="">根目录（不归属文件夹）</option>` +
    folders
      .map(
        (folder) =>
          `<option value="${html(folder.id)}" ${initial === folder.id ? "selected" : ""}>${html(folder.name)}</option>`,
      )
      .join("")
  );
}

function folderSelect(folders, initial = "") {
  return `<label class="field">
    <span class="field-label">归属文件夹</span>
    <select class="select" name="folder">
      ${folderOptionsHtml(folders, initial)}
    </select>
  </label>`;
}

function shouldSkipBlurValidation(event) {
  return Boolean(event.relatedTarget?.closest?.("[data-password-toggle], [data-modal-close], button[type='submit']"));
}

function bindNameBlurValidation(modal, maxLen = 100) {
  const form = modal.querySelector("form");
  modal.addEventListener("focusout", (event) => {
    const field = event.target;
    if (field?.name !== "name" || shouldSkipBlurValidation(event)) return;
    const value = String(field.value ?? "").trim();
    if (!value || value.length > maxLen) {
      setFieldError(form, field, `名称不能为空，且长度不能超过 ${maxLen} 个字符。`);
    }
  });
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

export function suggestCopyTitle(sourceTitle, ownedTitlesSet = new Set()) {
  const existing = new Set(
    Array.from(ownedTitlesSet || [], (item) => String(item ?? "").trim()).filter(Boolean),
  );
  let baseTitle = String(sourceTitle ?? "").trim() || "未命名流程图";
  const suffixPattern = /(?:\s+副本(?:\s+\d+)?|\s+\(\d+\)|\s*（\d+）)$/;
  while (suffixPattern.test(baseTitle)) {
    const stripped = baseTitle.replace(suffixPattern, "").trim();
    if (!stripped) break;
    baseTitle = stripped;
  }

  for (let n = 2; n < 10000; n++) {
    const suffix = ` (${n})`;
    const maxBaseLen = Math.max(1, 100 - suffix.length);
    const candidate = `${baseTitle.slice(0, maxBaseLen).trimEnd()}${suffix}`;
    if (!existing.has(candidate)) {
      return candidate;
    }
  }
  return `${baseTitle.slice(0, 90).trimEnd()} (${Date.now() % 10000})`;
}

function collectInitialOwnedTitles(ctx, diagram, extraTitles = null) {
  const titles = new Set();
  if (diagram?.isOwner && diagram?.title) {
    titles.add(String(diagram.title).trim());
  }
  if (extraTitles) {
    for (const item of extraTitles) {
      if (item) titles.add(String(item).trim());
    }
  }
  const fromGetter = ctx?.getOwnedCachedTitles?.();
  if (fromGetter) {
    for (const item of fromGetter) {
      if (item) titles.add(String(item).trim());
    }
  }
  const cached = ctx?.cachedDiagrams;
  if (cached) {
    const entries =
      cached instanceof Map ? cached.values() : Array.isArray(cached) ? cached : [];
    for (const item of entries) {
      if (item?.isOwner && item?.title) {
        titles.add(String(item.title).trim());
      }
    }
  }
  return titles;
}

async function fetchOwnedDiagramTitles(seedTitles = null) {
  const titles = new Set(seedTitles || []);
  try {
    const first = await api.listDiagrams({
      scope: "owned",
      page: 1,
      pageSize: 100,
      includeThumbnails: false,
    });
    for (const item of first?.items || []) {
      if (item?.title) titles.add(String(item.title).trim());
    }
    const totalPages = Math.min(Number(first?.totalPages || 1), 10);
    if (totalPages > 1) {
      const tasks = [];
      for (let page = 2; page <= totalPages; page++) {
        tasks.push(
          api.listDiagrams({
            scope: "owned",
            page,
            pageSize: 100,
            includeThumbnails: false,
          }),
        );
      }
      const restPages = await Promise.all(tasks);
      for (const next of restPages) {
        for (const item of next?.items || []) {
          if (item?.title) titles.add(String(item.title).trim());
        }
      }
    }
  } catch {
    // 预取失败时退化为按已知标题集合生成默认递增标题，重名交由服务端 409 校验兜底
  }
  return titles;
}

export function openCopyDiagramDialog(
  diagram,
  { folders = null, ctx = null, knownOwnedTitles = null, navigate, toast, fromEditor = false } = {},
) {
  const hasProvidedFolders = Array.isArray(folders);
  const initialFolders = hasProvidedFolders
    ? folders
    : Array.isArray(ctx?.folders)
      ? ctx.folders
      : [];
  const initialTitles = collectInitialOwnedTitles(ctx, diagram, knownOwnedTitles);
  let currentSuggestedTitle = suggestCopyTitle(diagram?.title ?? "", initialTitles);

  const initialDefaultFolderId =
    diagram?.isOwner &&
    diagram?.folderId &&
    initialFolders.some((folder) => folder.id === diagram.folderId)
      ? diagram.folderId
      : "";

  const modal = openModal({
    title: fromEditor ? "另存为个人副本" : "另存为副本",
    subtitle: fromEditor
      ? "副本基于最近一次已保存的内容生成，归你个人所有，修改或删除副本均不影响原图。"
      : "副本归你个人所有，默认为私有，修改副本不会影响原图。",
    body:
      nameInput("副本名称", currentSuggestedTitle, "请输入副本名称", 100) +
      folderSelect(initialFolders, initialDefaultFolderId),
    submitLabel: "创建副本",
    async onSubmit(fields, node, form) {
      const title = filledName(fields, form, 100);
      const folderId = String(fields.get("folder") ?? "").trim() || null;
      try {
        const created = await api.copyDiagram(diagram.id, { title, folderId });
        if (!node.open) return;
        toast(fromEditor ? "已创建个人副本并打开" : "已创建个人副本");
        navigate(`editor/${created.id}`);
      } catch (err) {
        if (err?.status === 409) {
          form?.elements.name?.setAttribute("aria-invalid", "true");
          form?.elements.name?.focus();
        }
        throw err;
      }
    },
  });

  const titleInput = modal.querySelector('input[name="name"]');
  const folderSelectEl = modal.querySelector('select[name="folder"]');
  const submitBtn = modal.querySelector('button[type="submit"]');
  let titleManuallyEdited = false;
  let folderManuallyChanged = false;
  let updatingFolderOptions = false;

  titleInput?.addEventListener("input", () => {
    titleManuallyEdited = true;
  });
  folderSelectEl?.addEventListener("change", () => {
    if (!updatingFolderOptions) {
      folderManuallyChanged = true;
    }
  });

  fetchOwnedDiagramTitles(initialTitles).then((ownedTitles) => {
    if (!modal.open || !titleInput?.isConnected || submitBtn?.disabled || titleManuallyEdited) {
      return;
    }
    const refinedTitle = suggestCopyTitle(diagram?.title ?? "", ownedTitles);
    if (refinedTitle && refinedTitle !== titleInput.value) {
      titleInput.value = refinedTitle;
      currentSuggestedTitle = refinedTitle;
    }
  });

  if (!hasProvidedFolders) {
    api
      .listFolders()
      .then((res) => {
        const fetchedFolders = res?.items || [];
        if (!modal.open || !folderSelectEl?.isConnected || submitBtn?.disabled) return;
        const targetFolderId = folderManuallyChanged
          ? fetchedFolders.some((folder) => folder.id === folderSelectEl.value)
            ? folderSelectEl.value
            : ""
          : diagram?.isOwner &&
              diagram?.folderId &&
              fetchedFolders.some((folder) => folder.id === diagram.folderId)
            ? diagram.folderId
            : "";

        updatingFolderOptions = true;
        try {
          folderSelectEl.innerHTML = folderOptionsHtml(fetchedFolders, targetFolderId);
          folderSelectEl.value = targetFolderId;
          folderSelectEl.dispatchEvent(new Event("change"));
          const shell = folderSelectEl.closest(".select-shell");
          if (shell?.classList.contains("is-open")) {
            const trigger = folderSelectEl._agSelect?.trigger;
            if (trigger) {
              trigger.click();
              trigger.click();
            }
          }
        } finally {
          updatingFolderOptions = false;
        }
      })
      .catch(() => {
        // 文件夹拉取失败时保留默认根目录选项
      });
  }

  bindNameBlurValidation(modal, 100);
  return modal;
}

function createDiagram(ctx, folders, folderId, importing) {
  const modal = openModal({
    title: importing ? "导入 .drawio 文件" : "新建流程图",
    subtitle: importing
      ? "选择本地 .drawio 文件，导入到你的工作台中继续编辑。"
      : "创建后默认仅自己可见，可随时分享或邀请协作者。",
    body:
      (importing
        ? `<label class="field">
            <span class="field-label">选择 .drawio 文件</span>
            <input class="input" name="file" type="file" accept=".drawio" required autofocus>
            <span class="field-hint">支持不超过 5 MB 的 .drawio 格式文件。</span>
          </label>` + nameInput("流程图名称", "", "选择文件后自动填入，可按需修改", 100, false)
        : nameInput("流程图名称", "", "例如：用户注册流程", 100, true)) +
      folderSelect(folders, folderId),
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
        const title = filledName(fields, form, 100);
        try {
          const created = await api.importDiagram(file, selectedFolderId, title);
          if (!node.open) return;
          ctx.toast("文件已导入并创建新图");
          ctx.navigate(`editor/${created.id}`);
        } catch (err) {
          if (err?.status === 409) {
            form?.elements.name?.setAttribute("aria-invalid", "true");
            form?.elements.name?.focus();
          }
          throw err;
        }
      } else {
        const title = filledName(fields, form, 100);
        try {
          const created = await api.createDiagram({ title, folderId: selectedFolderId });
          if (!node.open) return;
          ctx.toast("流程图已创建");
          ctx.navigate(`editor/${created.id}`);
        } catch (err) {
          if (err?.status === 409) {
            form?.elements.name?.setAttribute("aria-invalid", "true");
            form?.elements.name?.focus();
          }
          throw err;
        }
      }
    },
  });

  if (importing) {
    const form = modal.querySelector("form");
    const fileInput = modal.querySelector('input[name="file"]');
    const titleInput = modal.querySelector('input[name="name"]');
    let lastAutoTitle = "";
    modal.addEventListener("change", (event) => {
      if (event.target !== fileInput) return;
      const selected = fileInput.files?.[0];
      if (!selected?.name) return;
      if (!selected.name.toLowerCase().endsWith(".drawio")) {
        setFieldError(form, fileInput, "仅支持导入 .drawio 后缀的文件。");
        return;
      }
      if (!selected.size || selected.size > maxFileSize) {
        setFieldError(form, fileInput, "文件大小须在 1 字节至 5 MB 之间。");
        return;
      }
      if (!titleInput) return;
      const derived = selected.name
        .replace(/\.drawio$/i, "")
        .trim()
        .slice(0, 100);
      if (!derived) return;
      const currentVal = titleInput.value.trim();
      if (!currentVal || currentVal === lastAutoTitle) {
        titleInput.value = derived;
        lastAutoTitle = derived;
        titleInput.dispatchEvent(new Event("input", { bubbles: true }));
      }
    });
  }
  bindNameBlurValidation(modal, 100);
}

function upsertFolder(ctx, folder) {
  const modal = openModal({
    title: folder ? "重命名文件夹" : "新建文件夹",
    subtitle: folder ? "修改文件夹名称不会影响其中的流程图。" : "使用文件夹归类整理你的个人流程图。",
    body: nameInput("文件夹名称", folder?.name ?? "", "例如：课程作业", 60),
    submitLabel: folder ? "保存名称" : "创建文件夹",
    async onSubmit(fields, _node, form) {
      const name = filledName(fields, form, 60);
      if (folder) {
        await api.updateFolder(folder.id, name, folder.color);
        await ctx.reload({ foldersDirty: true });
        ctx.toast("文件夹名称已更新");
      } else {
        await api.createFolder(name);
        await ctx.reload({ foldersDirty: true });
        ctx.toast("文件夹已创建");
      }
    },
  });
  bindNameBlurValidation(modal, 60);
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
        await ctx.reload({ foldersDirty: true });
      } else {
        await ctx.reload({ foldersDirty: true });
      }
    },
  });
}

function renameDiagram(ctx, diagram) {
  const modal = openModal({
    title: "重命名流程图",
    body: nameInput("流程图名称", diagram.title, "", 100),
    submitLabel: "保存",
    async onSubmit(fields, _node, form) {
      const title = filledName(fields, form, 100);
      try {
        await api.renameDiagram(diagram.id, title);
      } catch (err) {
        if (err?.status === 409) {
          form?.elements.name?.setAttribute("aria-invalid", "true");
          form?.elements.name?.focus();
        }
        throw err;
      }
      diagram.title = title;
      await ctx.reload({ foldersDirty: false });
      ctx.toast("流程图名称已更新");
    },
  });
  bindNameBlurValidation(modal, 100);
}

function moveDiagram(ctx, diagram, folders) {
  openModal({
    title: "移动流程图",
    subtitle: `当前流程图：${diagram.title}`,
    body: folderSelect(folders, diagram.folderId ?? ""),
    submitLabel: "确认移动",
    async onSubmit(fields) {
      const targetFolderId = String(fields.get("folder") ?? "").trim() || null;
      const prevFolderId = diagram.folderId || null;
      const folderChanged = prevFolderId !== targetFolderId;
      await api.moveDiagramFolder(diagram.id, targetFolderId);
      diagram.folderId = targetFolderId;
      await ctx.reload({ foldersDirty: folderChanged });
      ctx.toast("流程图位置已更新");
    },
  });
}

function copyDiagram(ctx, diagram, folders) {
  openCopyDiagramDialog(diagram, {
    folders,
    ctx,
    navigate: ctx.navigate,
    toast: ctx.toast,
    fromEditor: false,
  });
}

function recycleDiagram(ctx, diagram) {
  openModal({
    title: "移入回收站",
    body: `<div class="callout callout--warn">${icon("warn", 16)}<span>「${html(diagram.title)}」将移入回收站并保留 30 天。移入后，已生成的分享链接将立即永久失效，协作者暂时无法访问。</span></div>`,
    submitLabel: "移入回收站",
    danger: true,
    async onSubmit() {
      const affectedFolder = Boolean(diagram.folderId);
      await api.moveToRecycleBin(diagram.id);
      await ctx.reload({ foldersDirty: affectedFolder });
      ctx.toast("流程图已移入回收站");
    },
  });
}

async function restoreDiagram(ctx, diagram) {
  const affectedFolder = diagram.folderId === undefined || Boolean(diagram.folderId);
  await api.restoreDiagram(diagram.id);
  await ctx.reload({ foldersDirty: affectedFolder });
  ctx.toast("流程图已还原至个人工作台");
}

function purgeDiagram(ctx, diagram) {
  const modal = openModal({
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
      await ctx.reload({ foldersDirty: false });
      ctx.toast("流程图已彻底删除");
    },
  });
  const form = modal.querySelector("form");
  modal.addEventListener("focusout", (event) => {
    const field = event.target;
    if (field?.name !== "confirmation" || shouldSkipBlurValidation(event)) return;
    const confirmation = String(field.value ?? "").trim();
    if (confirmation && confirmation !== "彻底删除") {
      setFieldError(form, field, "确认文字不匹配，请准确输入「彻底删除」。");
    }
  });
}

function passwordDialog(ctx) {
  const modal = openModal({
    title: "修改登录密码",
    subtitle: "修改成功后，其他已登录设备需使用新密码重新登录。",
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
      clearFormErrors(form);
      const current = String(fields.get("current") ?? "");
      const next = String(fields.get("next") ?? "");
      const confirm = String(fields.get("confirm") ?? "");
      if (!current) {
        form.elements.current?.setAttribute("aria-invalid", "true");
        form.elements.current?.focus();
        throw new Error("请输入当前密码。");
      }
      if (next.length < 8 || next.length > 64) {
        form.elements.next?.setAttribute("aria-invalid", "true");
        form.elements.next?.focus();
        throw new Error("新密码长度须在 8 至 64 位之间。");
      }
      if (next === current) {
        form.elements.next?.setAttribute("aria-invalid", "true");
        form.elements.next?.focus();
        throw new Error("新密码不能与当前密码相同。");
      }
      if (next !== confirm) {
        form.elements.confirm?.setAttribute("aria-invalid", "true");
        form.elements.confirm?.focus();
        throw new Error("两次输入的新密码不一致。");
      }
      let refreshed;
      try {
        refreshed = await api.changePassword(current, next);
      } catch (err) {
        if (err?.status === 400 || err?.status === 401) {
          form.elements.current?.setAttribute("aria-invalid", "true");
          form.elements.current?.focus();
        }
        throw err;
      }
      setAccessToken(refreshed.accessToken);
      ctx.toast("密码修改成功");
    },
  });

  const form = modal.querySelector("form");
  modal.addEventListener("input", (event) => {
    const field = event.target;
    if (field?.name !== "confirm") return;
    const next = String(form.elements.next?.value ?? "");
    const confirm = String(field.value ?? "");
    if (confirm && confirm !== next) {
      setFieldError(form, field, "两次输入的新密码不一致。");
    }
  });
  modal.addEventListener("focusout", (event) => {
    const field = event.target;
    if (shouldSkipBlurValidation(event)) return;
    const current = String(form.elements.current?.value ?? "");
    const next = String(form.elements.next?.value ?? "");
    const confirm = String(form.elements.confirm?.value ?? "");
    if (field?.name === "current") {
      if (!current) setFieldError(form, field, "请输入当前密码。");
    } else if (field?.name === "next") {
      if (next.length < 8 || next.length > 64) {
        setFieldError(form, field, "新密码长度须在 8 至 64 位之间。");
      } else if (current && next === current) {
        setFieldError(form, field, "新密码不能与当前密码相同。");
      }
    } else if (field?.name === "confirm") {
      if (confirm !== next) {
        setFieldError(form, field, "两次输入的新密码不一致。");
      }
    }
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
