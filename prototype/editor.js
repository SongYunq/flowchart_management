import { api } from "./api.js";
import { extractGridFromXml, mountDrawioBridge } from "./drawio-bridge.js";
import { hasPermission } from "./store.js";
import { escapeHtml as html, formatBytes, icon, openModal, timestamp } from "./ui.js";
import { openCopyDiagramDialog } from "./workspace-actions.js";

function dataUrlToBlob(dataUrl) {
  const commaIdx = dataUrl.indexOf(",");
  if (commaIdx < 0) throw new Error("导出数据格式无效。");
  const meta = dataUrl.slice(0, commaIdx);
  const body = dataUrl.slice(commaIdx + 1);
  const mimeMatch = meta.match(/^data:([^;,]+)/i);
  const mime = mimeMatch ? mimeMatch[1] : "application/octet-stream";

  if (/;base64/i.test(meta)) {
    const binary = atob(body);
    const bytes = new Uint8Array(binary.length);
    for (let i = 0; i < binary.length; i++) {
      bytes[i] = binary.charCodeAt(i);
    }
    return new Blob([bytes], { type: mime });
  }
  return new Blob([decodeURIComponent(body)], { type: mime });
}

function triggerDownload(blob, filename) {
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = filename;
  document.body.append(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1500);
}

function openExportDialog(diagram, bridge, toast) {
  const node = openModal({
    title: "导出流程图",
    subtitle: diagram.title,
    hideFooter: true,
    body: `<p class="field-hint">选择需要下载的文件格式：</p>
    <div style="display:grid;grid-template-columns:repeat(3,1fr);gap:10px;margin-top:8px;">
      <button type="button" class="btn btn-secondary" style="height:72px;border-radius:16px;flex-direction:column;gap:6px;" data-export="png">
        ${icon("download", 16)}<strong>PNG 图片</strong>
      </button>
      <button type="button" class="btn btn-secondary" style="height:72px;border-radius:16px;flex-direction:column;gap:6px;" data-export="svg">
        ${icon("download", 16)}<strong>SVG 矢量图</strong>
      </button>
      <button type="button" class="btn btn-secondary" style="height:72px;border-radius:16px;flex-direction:column;gap:6px;" data-export="drawio">
        ${icon("download", 16)}<strong>.drawio 源文件</strong>
      </button>
    </div>`,
  });

  node.addEventListener("click", async (event) => {
    const btn = event.target.closest("[data-export]");
    if (!btn || btn.disabled) return;
    const type = btn.dataset.export;
    const allBtns = node.querySelectorAll("[data-export]");
    allBtns.forEach((b) => (b.disabled = true));

    const err = node.querySelector(".form-error");
    err.hidden = true;

    try {
      const safeTitle = (diagram.title || "diagram").replace(/[\\/:*?"<>|]/g, "_");
      if (type === "drawio") {
        await api.downloadRawDrawio(diagram.id, safeTitle);
      } else {
        const exported = await bridge.exportFormat(type, {
          scale: type === "png" ? 2 : 1,
          border: 14,
        });
        const blob = dataUrlToBlob(exported.data);
        triggerDownload(blob, `${safeTitle}.${type}`);
      }
      if (node.open) node.close();
      toast(`已导出 ${diagram.title}.${type}`);
    } catch (e) {
      err.textContent = e.message || "导出失败，请稍后重试。";
      err.hidden = false;
      allBtns.forEach((b) => (b.disabled = false));
    }
  });
}

export function mountEditor(root, ctx) {
  const { account, mode, navigate, toast } = ctx;
  const readonly = mode !== "edit";

  let diagram = ctx.diagram;
  let basedOn = diagram?.currentVersion ?? 0;
  let latestKnownVersion = diagram?.currentVersion ?? 0;
  let dirty = false;
  let saving = false;
  let reloadingLatest = false;
  let historyOpen = false;
  let versions = [];
  let selectedVersion = null;
  let disposed = false;

  root.innerHTML = `<section class="ed-page">
    <header class="ed-header" data-ed-header></header>
    <div class="ed-banner" data-ed-banner hidden></div>
    <div class="ed-main ed-main--drawio" data-ed-main>
      <div class="ed-stage-wrap drawio-stage-wrap">
        <div class="drawio-stage-host" data-drawio-main></div>
        <div class="drawio-preview-host" data-drawio-preview hidden></div>
      </div>
      <aside class="ed-history" aria-label="历史版本" data-ed-history hidden></aside>
    </div>
  </section>`;

  const headerEl = root.querySelector("[data-ed-header]");
  const bannerEl = root.querySelector("[data-ed-banner]");
  const mainEl = root.querySelector("[data-ed-main]");
  const mainStageEl = root.querySelector("[data-drawio-main]");
  const previewStageEl = root.querySelector("[data-drawio-preview]");
  const historyEl = root.querySelector("[data-ed-history]");

  let previewBridge = null;

  const mainBridge = mountDrawioBridge(mainStageEl, {
    readonly,
    initialXml: diagram?.xml ?? null,
    showGrid: diagram?.showGrid ?? true,
    onDirtyChange() {
      if (readonly || selectedVersion || dirty) return;
      dirty = true;
      updateChrome();
    },
    onSaveShortcut() {
      if (!readonly && !selectedVersion && !saving) {
        performSave();
      }
    },
  });

  function canShareDiagram() {
    return (
      !readonly &&
      diagram?.isOwner &&
      (hasPermission(account, "diagram.share") || hasPermission(account, "diagram.transfer"))
    );
  }

  function canCopyDiagram() {
    return !readonly && hasPermission(account, "diagram.create");
  }

  function updateChrome() {
    if (disposed) return;

    const shareTotal = diagram?.isOwner
      ? (diagram.activeShareLinkCount || 0) + (diagram.collaboratorCount || 0)
      : 0;

    const hasNewerRemote = !readonly && latestKnownVersion > basedOn;

    const statusBadge = readonly
      ? `<span class="badge badge--accent">${icon("eye", 12)}<span>${html(ctx.readonlyLabel || "只读预览")}</span></span>`
      : selectedVersion
        ? `<span class="badge badge--warn badge-dot">预览第 ${selectedVersion.versionNumber} 版</span>`
        : saving
          ? `<span class="badge badge--accent badge-dot">正在保存…</span>`
          : dirty
            ? `<span class="badge badge--warn badge-dot">有未保存的修改</span>`
            : basedOn >= 1
              ? `<span class="badge badge--good badge-dot">已保存 · 版本 ${basedOn}</span>`
              : `<span class="badge badge-dot">尚未保存</span>`;

    const remoteNewerBadge = hasNewerRemote
      ? `<span class="badge badge--warn">已有新版 v${latestKnownVersion}</span>`
      : "";

    const leftNav =
      mode === "guest"
        ? `<span class="brand-orb">${icon("logo", 17)}</span><strong style="font-size:14px;">在线流程图 · 分享浏览</strong>`
        : `<button type="button" class="btn btn-secondary btn-sm" data-ed-action="back">${icon("back", 14)}<span>返回工作台</span></button>`;

    const rightControls = readonly
      ? `<span class="badge">${icon("eye", 13)}<span>只读模式</span></span>`
      : `<button type="button" class="btn btn-secondary btn-sm"${historyOpen ? ' style="border-color:var(--obsidian);background:var(--bg-subtle);"' : ""} data-ed-action="history">
           ${icon("clock", 14)}<span>历史版本</span>
         </button>
         ${canCopyDiagram() ? `<button type="button" class="btn btn-secondary btn-sm" data-ed-action="copy">${icon("copy", 14)}<span>另存为副本</span></button>` : ""}
         <button type="button" class="btn btn-secondary btn-sm" data-ed-action="export" ${basedOn < 1 ? 'disabled title="请先保存至少一个版本后再导出"' : ""}>
           ${icon("download", 14)}<span>导出</span>
         </button>
         ${
           canShareDiagram()
             ? `<button type="button" class="btn btn-secondary btn-sm" data-ed-action="share">
                  ${icon("link", 14)}<span>分享</span>${shareTotal ? `<span class="badge badge--mono">${shareTotal}</span>` : ""}
                </button>`
             : ""
         }
         <button type="button" class="btn btn-primary btn-sm" style="padding:0 16px;" data-ed-action="save" ${selectedVersion || saving ? "disabled" : ""}>
           ${icon("save", 14)}<span>${saving ? "保存中" : "保存"}</span>
         </button>`;

    headerEl.innerHTML = `${leftNav}
      <span class="ed-divider"></span>
      <div class="ed-header-title">
        <h1>${html(diagram?.title || "流程图")}</h1>
        ${statusBadge}
        ${remoteNewerBadge}
      </div>
      <div class="ed-header-actions">${rightControls}</div>`;

    if (selectedVersion && !readonly) {
      const previewActionBtn =
        selectedVersion.versionNumber !== latestKnownVersion
          ? `<button type="button" class="btn btn-primary btn-sm" data-ed-action="restore">${icon("restore", 13)}<span>回滚到此版本</span></button>`
          : latestKnownVersion > basedOn
            ? `<button type="button" class="btn btn-primary btn-sm" data-ed-action="reload-latest"><span>载入此最新版</span></button>`
            : "";

      bannerEl.hidden = false;
      bannerEl.innerHTML = `<span>正在只读预览第 <strong>${selectedVersion.versionNumber}</strong> 版（当前编辑画布已安全保留）</span>
        <button type="button" class="btn btn-secondary btn-sm" data-ed-action="return-current">返回当前画布</button>
        ${previewActionBtn}`;
    } else {
      bannerEl.hidden = true;
      bannerEl.innerHTML = "";
    }

    mainEl.className = readonly
      ? "ed-main ed-main--drawio ed-main--readonly"
      : historyOpen
        ? "ed-main ed-main--drawio ed-main--with-history"
        : "ed-main ed-main--drawio";

    if (historyOpen && !readonly) {
      historyEl.hidden = false;
      renderHistoryDrawer();
    } else {
      historyEl.hidden = true;
    }
  }

  function renderHistoryDrawer() {
    const hasNewerRemote = latestKnownVersion > basedOn;
    const remoteCallout = hasNewerRemote
      ? `<div class="callout callout--warn" style="margin-bottom:12px;">
          ${icon("warn", 16)}
          <div style="display:grid;gap:8px;min-width:0;">
            <span>其他协作者已保存新版本（v${latestKnownVersion}），当前画布仍停留在 v${basedOn}</span>
            <div>
              <button type="button" class="btn btn-primary btn-sm" data-ed-action="reload-latest">载入最新版 v${latestKnownVersion}</button>
            </div>
          </div>
        </div>`
      : "";

    const bottomActionBtn = selectedVersion
      ? selectedVersion.versionNumber !== latestKnownVersion
        ? `<button type="button" class="btn btn-primary" data-ed-action="restore">${icon("restore", 15)}<span>回滚到此版本</span></button>`
        : hasNewerRemote
          ? `<button type="button" class="btn btn-primary" data-ed-action="reload-latest"><span>载入此最新版</span></button>`
          : ""
      : "";

    historyEl.innerHTML = `<div>
        <div class="ed-panel-head">
          <span>历史版本 <span class="mono" style="color:var(--ink-muted);font-weight:500;">${versions.length}/20</span></span>
          <button type="button" class="btn-icon btn-ghost btn-sm" data-ed-action="history" aria-label="关闭历史版本">${icon("close", 15)}</button>
        </div>
        <p class="field-hint" style="margin-bottom:12px;">每次保存自动记录版本（最多保留最近 20 个版本），点击可预览历史内容或回滚。</p>
        ${remoteCallout}
        <div class="version-list">
          ${
            versions.length
              ? versions
                  .map((v) => {
                    const active = selectedVersion?.versionNumber === v.versionNumber;
                    let badgeHtml = "";
                    if (hasNewerRemote) {
                      if (v.versionNumber === latestKnownVersion) {
                        badgeHtml = `<span class="badge badge--accent badge-dot">最新</span>`;
                      } else if (v.versionNumber === basedOn) {
                        badgeHtml = `<span class="badge badge--good badge-dot">当前画布</span>`;
                      } else if (active) {
                        badgeHtml = `<span class="badge badge--warn badge-dot">预览中</span>`;
                      }
                    } else if (v.versionNumber === basedOn || v.isCurrent) {
                      badgeHtml = `<span class="badge badge--good badge-dot">当前</span>`;
                    } else if (active) {
                      badgeHtml = `<span class="badge badge--warn badge-dot">预览中</span>`;
                    }

                    return `<button type="button" class="version-card" data-ed-action="preview-version" data-number="${v.versionNumber}" aria-pressed="${active}">
                      <div class="version-card-top">
                        <strong class="mono">第 ${v.versionNumber} 版</strong>
                        ${badgeHtml}
                      </div>
                      <small class="mono">${timestamp(v.createdAt)}</small>
                      <small>${html(v.author?.name || "未知作者")} · ${formatBytes(v.sizeBytes)}</small>
                    </button>`;
                  })
                  .join("")
              : `<p class="field-hint">尚未生成任何已保存版本。</p>`
          }
        </div>
      </div>
      ${bottomActionBtn}`;
  }

  function closeVersionPreview() {
    selectedVersion = null;
    if (previewBridge) {
      previewBridge.destroy();
      previewBridge = null;
    }
    previewStageEl.hidden = true;
    previewStageEl.replaceChildren();
    updateChrome();
  }

  async function refreshHistoryList() {
    if (readonly) return;
    try {
      const res = await api.listVersions(diagram.id);
      if (disposed) return;
      versions = res.items || [];
      latestKnownVersion = Math.max(basedOn, res.currentVersion ?? basedOn);
      updateChrome();
    } catch (e) {
      toast(e.message);
    }
  }

  async function executeReloadLatest() {
    if (readonly || reloadingLatest) return;
    reloadingLatest = true;
    try {
      const latest = await api.getDiagram(diagram.id);
      if (disposed) return;
      if (selectedVersion) {
        closeVersionPreview();
      }
      diagram = latest;
      basedOn = latest.currentVersion;
      latestKnownVersion = latest.currentVersion;
      dirty = false;
      await mainBridge.reloadXml(latest.xml, latest.showGrid);
      if (disposed) return;
      if (historyOpen) {
        await refreshHistoryList();
      } else {
        updateChrome();
      }
      toast(`已载入最新版本 v${latest.currentVersion}`);
    } finally {
      reloadingLatest = false;
    }
  }

  async function requestReloadLatest() {
    if (readonly || reloadingLatest) return;
    if (dirty) {
      openModal({
        title: `载入最新版 v${latestKnownVersion}？`,
        body: `<div class="callout callout--warn">${icon("warn", 16)}<span>当前画布有尚未保存的修改，载入最新版 v${latestKnownVersion} 将放弃当前未保存内容。</span></div>`,
        submitLabel: `放弃修改并载入 v${latestKnownVersion}`,
        danger: true,
        async onSubmit() {
          await executeReloadLatest();
        },
      });
      return;
    }
    try {
      await executeReloadLatest();
    } catch (err) {
      toast(err.message);
    }
  }

  async function previewHistoricalVersion(verNo) {
    try {
      const detail = await api.getVersion(diagram.id, verNo);
      if (disposed) return;
      selectedVersion = detail;
      previewStageEl.hidden = false;

      if (previewBridge) {
        await previewBridge.reloadXml(detail.xml, detail.showGrid);
      } else {
        previewBridge = mountDrawioBridge(previewStageEl, {
          readonly: true,
          initialXml: detail.xml,
          showGrid: detail.showGrid,
        });
      }
      updateChrome();
    } catch (e) {
      toast(e.message);
    }
  }

  async function performSave({ forceOverwrite = false, snapshotOverride = null } = {}) {
    if (readonly || saving || selectedVersion) return;
    saving = true;
    updateChrome();

    let snapshot = snapshotOverride;
    try {
      if (!snapshot) {
        snapshot = await mainBridge.captureSaveSnapshot();
      }
      const xml = snapshot.xml;
      const showGrid = extractGridFromXml(xml, diagram.showGrid ?? true);

      const saved = await api.saveDiagramContent(diagram.id, {
        baseVersion: basedOn,
        forceOverwrite,
        xml,
        showGrid,
        thumbnail: snapshot.thumbnail,
      });

      if (disposed) return;

      basedOn = saved.currentVersion;
      latestKnownVersion = saved.currentVersion;
      diagram.currentVersion = saved.currentVersion;
      diagram.sizeBytes = saved.sizeBytes;
      diagram.showGrid = saved.showGrid;
      diagram.updatedAt = saved.updatedAt;
      diagram.xml = xml;
      if (snapshot.thumbnail) {
        diagram.thumbnail = snapshot.thumbnail;
      }

      mainBridge.markSaved(xml);
      dirty = false;
      saving = false;

      if (historyOpen) {
        await refreshHistoryList();
      } else {
        updateChrome();
      }

      toast(`已保存为 v${saved.currentVersion}`);
    } catch (err) {
      saving = false;

      if (err.status === 409 && err.code === "VERSION_CONFLICT") {
        const latestVer = err.details?.currentVersion ?? basedOn + 1;
        latestKnownVersion = Math.max(basedOn, latestKnownVersion, latestVer);
        updateChrome();
        const lastAuthor = err.details?.lastAuthorName || "其他协作者";
        const captured = snapshot || {
          xml: mainBridge.getCurrentXml(),
          thumbnail: null,
        };

        const dialog = openModal({
          title: "检测到版本保存冲突",
          subtitle: `当前画布基于 v${basedOn}，${lastAuthor} 已保存最新 v${latestVer}。`,
          hideFooter: true,
          body: `<div class="callout callout--warn">${icon("warn", 16)}<span>在你编辑期间，该流程图已有新的保存记录。你可以放弃当前修改并载入 v${latestVer}，或将当前内容保存为新版本。</span></div>
            <div style="display:flex;justify-content:flex-end;gap:8px;margin-top:8px;">
              <button type="button" class="btn btn-secondary" data-conflict="discard">放弃修改并载入 v${latestVer}</button>
              <button type="button" class="btn btn-danger" data-conflict="overwrite">覆盖并保存新版本</button>
            </div>`,
        });

        dialog.addEventListener("click", async (ev) => {
          const choice = ev.target.closest("[data-conflict]")?.dataset.conflict;
          if (!choice) return;
          dialog.close();

          if (choice === "discard") {
            try {
              const latest = await api.getDiagram(diagram.id);
              if (disposed) return;
              diagram = latest;
              basedOn = latest.currentVersion;
              latestKnownVersion = latest.currentVersion;
              dirty = false;
              await mainBridge.reloadXml(latest.xml, latest.showGrid);
              if (historyOpen) await refreshHistoryList();
              else updateChrome();
              toast(`已放弃未保存修改并载入最新版 v${latest.currentVersion}`);
            } catch (reloadErr) {
              toast(reloadErr.message);
            }
          } else if (choice === "overwrite") {
            await performSave({ forceOverwrite: true, snapshotOverride: captured });
          }
        });
        return;
      }

      updateChrome();
      toast(err.message);
    }
  }

  function confirmRollback() {
    if (!selectedVersion) return;
    const targetNum = selectedVersion.versionNumber;
    openModal({
      title: `回滚至第 ${targetNum} 版`,
      body: `<div class="callout callout--accent">${icon("info", 16)}<span>将以第 ${targetNum} 版的内容保存为一个新的当前版本，已有历史版本仍会保留。${dirty ? "当前画布中未保存的修改将被放弃。" : ""}</span></div>`,
      submitLabel: "确认回滚",
      async onSubmit() {
        const res = await api.rollbackVersion(diagram.id, targetNum);
        if (disposed) return;
        closeVersionPreview();
        basedOn = res.currentVersion;
        latestKnownVersion = res.currentVersion;
        diagram.currentVersion = res.currentVersion;
        diagram.sizeBytes = res.sizeBytes;
        diagram.showGrid = res.showGrid;
        diagram.updatedAt = res.updatedAt;
        diagram.xml = res.xml;
        dirty = false;
        await mainBridge.reloadXml(res.xml, res.showGrid);
        if (historyOpen) {
          await refreshHistoryList();
        } else {
          updateChrome();
        }
        toast(`已回滚至 v${targetNum}，生成新版本 v${res.currentVersion}`);
      },
    });
  }

  function copyFromEditor() {
    openCopyDiagramDialog(diagram, {
      folders: Array.isArray(ctx.folders) && ctx.folders.length > 0 ? ctx.folders : null,
      ctx,
      navigate,
      toast,
      fromEditor: true,
    });
  }

  async function onClick(event) {
    const btn = event.target.closest("[data-ed-action]");
    if (!btn || btn.disabled) return;
    const cmd = btn.dataset.edAction;

    if (cmd === "back") {
      if (dirty && !readonly) {
        openModal({
          title: "离开画布？",
          body: `<div class="callout callout--warn">${icon("warn", 16)}<span>当前画布有尚未保存的修改，直接离开将丢失本次未保存更改。</span></div>`,
          submitLabel: "放弃修改并离开",
          danger: true,
          onSubmit() {
            dirty = false;
            navigate("mine");
          },
        });
      } else {
        navigate("mine");
      }
      return;
    }

    if (readonly) return;

    if (cmd === "history") {
      historyOpen = !historyOpen;
      if (!historyOpen && selectedVersion) {
        closeVersionPreview();
      } else if (historyOpen) {
        updateChrome();
        await refreshHistoryList();
      } else {
        updateChrome();
      }
      return;
    }

    if (cmd === "preview-version") {
      const verNo = Number(btn.dataset.number);
      if (Number.isInteger(verNo) && verNo >= 1) {
        await previewHistoricalVersion(verNo);
      }
      return;
    }

    if (cmd === "return-current") {
      closeVersionPreview();
      return;
    }

    if (cmd === "restore") {
      confirmRollback();
      return;
    }

    if (cmd === "reload-latest") {
      await requestReloadLatest();
      return;
    }

    if (cmd === "save") {
      await performSave();
      return;
    }

    if (cmd === "copy") {
      copyFromEditor();
      return;
    }

    if (cmd === "export") {
      if (basedOn < 1) {
        toast("请先保存至少一个版本后再导出");
        return;
      }
      openExportDialog(diagram, mainBridge, toast);
      return;
    }

    if (cmd === "share" && canShareDiagram()) {
      btn.disabled = true;
      try {
        await openShareDialog(diagram.id, {
          account,
          navigate,
          toast,
          onChanged: async () => {
            try {
              const latest = await api.getDiagram(diagram.id);
              if (disposed) return;
              if (!latest.isOwner) {
                navigate("mine");
                return;
              }
              diagram.activeShareLinkCount = latest.activeShareLinkCount;
              diagram.collaboratorCount = latest.collaboratorCount;
              updateChrome();
            } catch {
              navigate("mine");
            }
          },
        });
      } finally {
        if (btn.isConnected) btn.disabled = false;
      }
    }
  }

  function onKeyDown(event) {
    if (
      !readonly &&
      !selectedVersion &&
      !document.querySelector("dialog[open]") &&
      (event.ctrlKey || event.metaKey) &&
      event.key.toLowerCase() === "s"
    ) {
      event.preventDefault();
      performSave();
    }
  }

  function onBeforeUnload(event) {
    if (dirty && !readonly) {
      event.preventDefault();
      event.returnValue = "";
    }
  }

  updateChrome();
  root.addEventListener("click", onClick);
  window.addEventListener("keydown", onKeyDown);
  window.addEventListener("beforeunload", onBeforeUnload);

  return () => {
    disposed = true;
    root.removeEventListener("click", onClick);
    window.removeEventListener("keydown", onKeyDown);
    window.removeEventListener("beforeunload", onBeforeUnload);
    previewBridge?.destroy();
    mainBridge.destroy();
  };
}

function shareUrl(token) {
  const base = window.location.href.split("#")[0];
  return `${base}#/shared/${encodeURIComponent(token)}`;
}

export async function openShareDialog(diagramId, ctx) {
  const { account, toast, navigate, onChanged, reload } = ctx;
  const canShare = hasPermission(account, "diagram.share");
  const canTransfer = hasPermission(account, "diagram.transfer");

  if (!canShare && !canTransfer) {
    toast("当前账号角色未开启分享或转交权限。");
    return;
  }

  let diagram;
  try {
    diagram = await api.getDiagram(diagramId);
  } catch (e) {
    toast(e.message);
    return;
  }

  if (!diagram.isOwner) {
    toast("仅流程图所有者可管理分享、协作者或转交所有权。");
    return;
  }

  const previousFocus = document.activeElement;
  const dialog = document.createElement("dialog");
  dialog.className = "modal modal--wide";
  const shareTitleId = `share-modal-title-${Math.random().toString(36).slice(2, 9)}`;
  dialog.setAttribute("aria-labelledby", shareTitleId);
  let activeTab = canShare ? "links" : "transfer";
  let manualCopy = "";
  let notice = "";
  let errMsg = "";

  let links = [];
  let collaborators = [];
  let versions = [];
  let collabCandidates = [];
  let transferCandidates = [];

  const onHash = () => dialog.close();
  window.addEventListener("hashchange", onHash);
  dialog.addEventListener(
    "close",
    () => {
      window.removeEventListener("hashchange", onHash);
      dialog.remove();
      if (previousFocus?.isConnected) previousFocus.focus();
    },
    { once: true },
  );

  async function loadShareData({ skipDiagramFetch = false } = {}) {
    const tasks = [skipDiagramFetch ? Promise.resolve(diagram) : api.getDiagram(diagramId)];
    if (canShare) {
      tasks.push(
        api.listShareLinks(diagramId),
        api.listCollaborators(diagramId),
        diagram.currentVersion >= 1 && (diagram.capabilities?.canViewVersions ?? true)
          ? api.listVersions(diagramId).catch(() => ({ items: [] }))
          : Promise.resolve({ items: [] }),
        api.lookupUsers({ purpose: "collaborator", excludeDiagramId: diagramId }),
      );
    }
    if (canTransfer) {
      tasks.push(api.lookupUsers({ purpose: "transfer" }));
    }

    const results = await Promise.all(tasks);
    diagram = results[0];
    let idx = 1;
    if (canShare) {
      links = results[idx++]?.items || [];
      collaborators = results[idx++]?.items || [];
      versions = results[idx++]?.items || [];
      collabCandidates = results[idx++]?.items || [];
    }
    if (canTransfer) {
      transferCandidates = results[idx++]?.items || [];
    }
  }

  function activeLinksCount() {
    return links.filter((l) => l.status === "active").length;
  }

  function renderTabs() {
    return `<nav class="modal-tabs" aria-label="分享与授权选项卡">
      ${
        canShare
          ? `<button type="button" class="modal-tab" data-tab="links" aria-pressed="${activeTab === "links"}">分享链接 (${activeLinksCount()})</button>
             <button type="button" class="modal-tab" data-tab="people" aria-pressed="${activeTab === "people"}">协作者 (${collaborators.length})</button>`
          : ""
      }
      ${
        canTransfer
          ? `<button type="button" class="modal-tab" data-tab="transfer" aria-pressed="${activeTab === "transfer"}">转交所有权</button>`
          : ""
      }
    </nav>`;
  }

  function renderLinksPanel() {
    const statusMap = {
      active: ["有效", "badge--good badge-dot"],
      expired: ["已过期", "badge-dot"],
      revoked: ["已撤销", "badge-dot"],
    };

    const listHtml = links.length
      ? `<ul class="share-list">${links
          .map((link) => {
            const [stLabel, stCls] = statusMap[link.status] || ["未知", ""];
            const url = shareUrl(link.token);
            const modeText = link.mode === "fixed" ? `固定版本 v${link.fixedVersion}` : "跟随最新版";
            const expText = link.expiresAt ? `有效至 ${timestamp(link.expiresAt)}` : "永久有效";
            return `<li class="share-item">
              <div class="share-item-main">
                <div style="display:flex;align-items:center;gap:8px;flex-wrap:wrap;">
                  <span class="badge ${stCls}">${stLabel}</span>
                  <strong>${html(modeText)}</strong>
                  <span class="badge badge--mono num">访问 ${link.visitCount} 次</span>
                </div>
                <div class="share-meta mono" style="margin-top:4px;font-size:12px;color:var(--ink-muted);">
                  创建于 ${timestamp(link.createdAt)} · ${expText}
                </div>
              </div>
              <div class="row-actions">
                ${
                  link.status === "active"
                    ? `<a class="btn btn-ghost btn-sm" href="${html(url)}" target="_blank" rel="noopener">${icon("external", 13)}<span>打开</span></a>
                       <button type="button" class="btn btn-secondary btn-sm" data-sh-cmd="copy-link" data-url="${html(url)}">${icon("copy", 13)}<span>复制链接</span></button>
                       <button type="button" class="btn btn-danger-ghost btn-sm" data-sh-cmd="revoke-link" data-link-id="${html(link.id)}">撤销</button>`
                    : ""
                }
              </div>
            </li>`;
          })
          .join("")}</ul>`
      : `<p class="field-hint" style="text-align:center;padding:16px 0;">暂未生成任何分享链接，流程图当前仅对所有者与已授权协作者可见。</p>`;

    const nowLocalMin = (() => {
      const d = new Date(Date.now() + 60 * 1000);
      const pad = (n) => String(n).padStart(2, "0");
      return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
    })();

    return `<form class="share-builder" data-sh-form="create-link" novalidate>
        <h3>创建只读分享链接</h3>
        ${
          diagram.currentVersion >= 1
            ? `<div class="form-row">
                 <label class="field">
                   <span class="field-label">查看模式</span>
                   <select class="select" name="mode">
                     <option value="latest">跟随最新版本（随保存更新）</option>
                     ${versions.length ? `<option value="fixed">指定历史版本（内容固定不变）</option>` : ""}
                   </select>
                 </label>
                 <label class="field" data-sh-fixed hidden>
                   <span class="field-label">锁定版本</span>
                   <select class="select" name="fixedVersion" disabled>
                     ${versions
                       .map(
                         (v) =>
                           `<option value="${v.versionNumber}">第 ${v.versionNumber} 版${v.isCurrent ? "（当前最新）" : ""}</option>`,
                       )
                       .join("")}
                   </select>
                 </label>
                 <label class="field">
                   <span class="field-label">有效期</span>
                   <select class="select" name="expiry">
                     <option value="7d">7 天内有效</option>
                     <option value="30d">30 天内有效</option>
                     <option value="1d">24 小时内有效</option>
                     <option value="never">不设期限（永久有效）</option>
                     <option value="custom">自定义截止时间</option>
                   </select>
                 </label>
                 <label class="field" data-sh-expiry hidden>
                   <span class="field-label">截止时间</span>
                   <input class="input" type="datetime-local" name="customExpiry" min="${nowLocalMin}" disabled>
                 </label>
                 <button type="submit" class="btn btn-primary" style="height:38px;">生成链接</button>
               </div>`
            : `<p class="field-hint">该流程图尚未保存任何版本，请先在画布点击「保存」生成第 1 版后再创建分享链接。</p>`
        }
      </form>
      ${
        manualCopy
          ? `<div class="callout" style="margin-bottom:10px;">
               ${icon("link", 15)}
               <input class="input mono" readonly value="${html(manualCopy)}" onclick="this.select()" aria-label="分享链接地址">
             </div>`
          : ""
      }
      ${listHtml}`;
  }

  function renderPeoplePanel() {
    const rows = collaborators
      .map(
        (c) => `<li class="share-item">
          <div class="person-cell">
            <span class="avatar">${html(c.name.slice(0, 1))}</span>
            <div>
              <div class="cell-title">${html(c.name)}</div>
              <div class="cell-sub mono">@${html(c.username)} · 授权于 ${timestamp(c.createdAt)}</div>
            </div>
          </div>
          <div class="row-actions">
            <select class="select select--sm" name="member-access" data-member-id="${html(c.userId)}" aria-label="${html(c.name)}的协作权限">
              <option value="view" ${c.accessLevel === "view" ? "selected" : ""}>仅查看</option>
              <option value="edit" ${c.accessLevel === "edit" ? "selected" : ""}>可编辑</option>
            </select>
            <button type="button" class="btn btn-danger-ghost btn-sm" style="height:32px;" data-sh-cmd="remove-member" data-member-id="${html(c.userId)}">移除</button>
          </div>
        </li>`,
      )
      .join("");

    return `<form class="share-builder" data-sh-form="add-member" novalidate>
        <h3>添加协作者</h3>
        ${
          collabCandidates.length
            ? `<div class="form-row">
                <label class="field">
                  <span class="field-label">选择账号</span>
                  <select class="select" name="member" required>
                    <option value="">请选择用户…</option>
                    ${collabCandidates
                      .map((u) => `<option value="${html(u.id)}">${html(u.name)}（@${html(u.username)}）</option>`)
                      .join("")}
                  </select>
                </label>
                <label class="field">
                  <span class="field-label">权限</span>
                  <select class="select" name="access">
                    <option value="view">仅查看</option>
                    <option value="edit">可编辑</option>
                  </select>
                </label>
                <button type="submit" class="btn btn-primary" style="height:38px;">添加</button>
              </div>`
            : `<p class="field-hint">当前暂无其他可添加的用户。</p>`
        }
      </form>
      ${rows ? `<ul class="share-list">${rows}</ul>` : `<p class="field-hint" style="text-align:center;padding:16px 0;">暂未添加协作者，目前仅你可见。</p>`}`;
  }

  function renderTransferPanel() {
    return `<div class="callout callout--danger">
        ${icon("warn", 16)}
        <span><strong>转交说明：</strong>转交后对方将成为该流程图的所有者，你将转为可编辑协作者，此前创建的分享链接将自动失效。</span>
      </div>
      <form class="share-builder" data-sh-form="transfer" novalidate>
        <h3>选择接收所有权的账号</h3>
        ${
          transferCandidates.length
            ? `<div class="form-row">
                <label class="field">
                  <span class="field-label">新所有者</span>
                  <select class="select" name="recipient" required>
                    <option value="">选择接收账号…</option>
                    ${transferCandidates
                      .map((u) => `<option value="${html(u.id)}">${html(u.name)}（@${html(u.username)}）</option>`)
                      .join("")}
                  </select>
                </label>
                <button type="submit" class="btn btn-danger" style="height:38px;">转交所有权</button>
              </div>`
            : `<p class="field-hint">当前暂无可接收所有权的其他用户。</p>`
        }
      </form>`;
  }

  function renderDialog() {
    const panelBody =
      activeTab === "links"
        ? renderLinksPanel()
        : activeTab === "people"
          ? renderPeoplePanel()
          : renderTransferPanel();

    dialog.innerHTML = `<div class="modal-form">
      <header class="modal-head">
        <div class="modal-head-text">
          <h2 id="${shareTitleId}">分享与协作者</h2>
          <p>${html(diagram.title)}</p>
        </div>
        <button type="button" class="btn-icon btn-ghost btn-sm" data-sh-close aria-label="关闭">${icon("close", 16)}</button>
      </header>
      ${renderTabs()}
      <div class="modal-body">
        ${panelBody}
        ${notice ? `<div class="callout callout--accent" data-sh-notice>${icon("check", 15)}<span>${html(notice)}</span></div>` : ""}
        <p class="form-error" role="alert" ${errMsg ? "" : "hidden"}>${html(errMsg)}</p>
      </div>
    </div>`;
  }

  function clearInlineError() {
    errMsg = "";
    dialog.querySelectorAll("[aria-invalid='true']").forEach((el) => el.removeAttribute("aria-invalid"));
    const box = dialog.querySelector(".form-error");
    if (box) {
      box.hidden = true;
      box.textContent = "";
    }
  }

  function showInlineError(message, invalidField = null, { focus = false } = {}) {
    errMsg = message || "操作未能完成，请稍后重试。";
    notice = "";
    const noticeBox = dialog.querySelector("[data-sh-notice]");
    if (noticeBox) noticeBox.hidden = true;
    dialog.querySelectorAll("[aria-invalid='true']").forEach((el) => el.removeAttribute("aria-invalid"));
    if (invalidField) {
      invalidField.setAttribute("aria-invalid", "true");
      if (focus) {
        const focusTarget = invalidField._agSelect?.trigger || invalidField;
        focusTarget.focus?.();
      }
    }
    const box = dialog.querySelector(".form-error");
    if (box) {
      box.textContent = errMsg;
      box.hidden = false;
    }
  }

  async function refreshAndRender(nextNotice = "") {
    await loadShareData();
    notice = nextNotice;
    errMsg = "";
    renderDialog();
    await onChanged?.();
    await reload?.();
  }

  dialog.addEventListener("input", (event) => {
    const field = event.target;
    clearInlineError();
    if (field?.name === "customExpiry") {
      const rawCustom = String(field.value ?? "").trim();
      if (rawCustom) {
        const parsed = new Date(rawCustom);
        if (Number.isNaN(parsed.getTime()) || parsed.getTime() <= Date.now()) {
          showInlineError("分享链接截止时间必须晚于当前时间。", field);
        }
      }
    }
  });

  dialog.addEventListener("change", async (event) => {
    const field = event.target;
    if (["mode", "expiry", "fixedVersion", "customExpiry", "member", "access", "recipient"].includes(field.name)) {
      clearInlineError();
    }
    if (field.name === "mode") {
      const box = dialog.querySelector("[data-sh-fixed]");
      const show = field.value === "fixed";
      box.hidden = !show;
      box.querySelector("select").disabled = !show;
    }
    if (field.name === "expiry") {
      const box = dialog.querySelector("[data-sh-expiry]");
      const show = field.value === "custom";
      box.hidden = !show;
      const input = box.querySelector("input");
      input.disabled = !show;
      if (show) input.focus();
    }
    if (field.name === "customExpiry") {
      const rawCustom = String(field.value ?? "").trim();
      if (rawCustom) {
        const parsed = new Date(rawCustom);
        if (Number.isNaN(parsed.getTime()) || parsed.getTime() <= Date.now()) {
          showInlineError("分享链接截止时间必须晚于当前时间。", field);
        }
      }
    }
    if (field.name === "member-access") {
      try {
        await api.updateCollaborator(diagramId, field.dataset.memberId, field.value);
        await refreshAndRender("协作者权限已即时更新");
      } catch (e) {
        errMsg = e.message;
        notice = "";
        renderDialog();
      }
    }
  });

  dialog.addEventListener("submit", async (event) => {
    const form = event.target.closest("[data-sh-form]");
    if (!form) return;
    event.preventDefault();
    clearInlineError();
    const values = new FormData(form);
    const submitBtn = form.querySelector('button[type="submit"]');
    if (submitBtn) submitBtn.disabled = true;

    try {
      if (form.dataset.shForm === "create-link") {
        const mode = String(values.get("mode") ?? "latest");
        const fixedVersion = mode === "fixed" ? Number(values.get("fixedVersion")) : null;
        const expChoice = String(values.get("expiry") ?? "7d");
        let expiresAt = null;
        const nowMs = Date.now();
        if (expChoice === "1d") expiresAt = new Date(nowMs + 86400 * 1000).toISOString();
        else if (expChoice === "7d") expiresAt = new Date(nowMs + 7 * 86400 * 1000).toISOString();
        else if (expChoice === "30d") expiresAt = new Date(nowMs + 30 * 86400 * 1000).toISOString();
        else if (expChoice === "custom") {
          const rawCustom = String(values.get("customExpiry") ?? "").trim();
          if (!rawCustom) {
            showInlineError("请选择自定义过期截止时间。", form.elements.customExpiry, { focus: true });
            return;
          }
          const parsed = new Date(rawCustom);
          if (Number.isNaN(parsed.getTime()) || parsed.getTime() <= nowMs) {
            showInlineError("分享链接截止时间必须晚于当前时间。", form.elements.customExpiry, { focus: true });
            return;
          }
          expiresAt = parsed.toISOString();
        }

        const created = await api.createShareLink(diagramId, { mode, fixedVersion, expiresAt });
        manualCopy = shareUrl(created.token);
        await refreshAndRender("已生成只读分享链接");
      }

      if (form.dataset.shForm === "add-member") {
        const userId = String(values.get("member") ?? "").trim();
        const accessLevel = values.get("access") === "edit" ? "edit" : "view";
        if (!userId) {
          showInlineError("请先选择要添加的用户。", form.elements.member, { focus: true });
          return;
        }
        await api.addCollaborator(diagramId, userId, accessLevel);
        manualCopy = "";
        await refreshAndRender("已添加协作者");
      }

      if (form.dataset.shForm === "transfer") {
        const recipientId = String(values.get("recipient") ?? "").trim();
        const recipient = transferCandidates.find((u) => u.id === recipientId);
        if (!recipient) {
          showInlineError("请选择接收所有权的目标账号。", form.elements.recipient, { focus: true });
          return;
        }

        openModal({
          title: "确认转交所有权",
          body: `<div class="callout callout--danger">${icon("warn", 16)}<span>确定将「${html(diagram.title)}」的所有权转交给 <strong>${html(recipient.name)}</strong> 吗？转交后你将转为可编辑协作者，原有的分享链接将自动失效。</span></div>`,
          submitLabel: "确认转交",
          danger: true,
          async onSubmit() {
            await api.transferOwnership(diagramId, recipient.id);
            dialog.close();
            toast(`已将所有权转交给 ${recipient.name}`);
            if (onChanged) await onChanged();
            else if (reload) await reload();
            else navigate?.("mine");
          },
        });
      }
    } catch (e) {
      showInlineError(e.message || "操作未能完成，请稍后重试。");
    } finally {
      if (submitBtn) submitBtn.disabled = false;
    }
  });

  dialog.addEventListener("click", async (event) => {
    if (event.target === dialog || event.target.closest("[data-sh-close]")) {
      dialog.close();
      return;
    }

    const tabBtn = event.target.closest("[data-tab]");
    if (tabBtn) {
      activeTab = tabBtn.dataset.tab;
      notice = "";
      errMsg = "";
      manualCopy = "";
      renderDialog();
      return;
    }

    const btn = event.target.closest("[data-sh-cmd]");
    if (!btn) return;
    const cmd = btn.dataset.shCmd;

    if (cmd === "copy-link") {
      const url = btn.dataset.url;
      manualCopy = url;
      try {
        await navigator.clipboard.writeText(url);
        notice = "分享链接已复制到剪贴板";
      } catch {
        notice = "请复制下方地址栏中的分享链接";
      }
      errMsg = "";
      renderDialog();
    }

    if (cmd === "revoke-link") {
      const linkId = btn.dataset.linkId;
      openModal({
        title: "撤销分享链接",
        body: `<div class="callout callout--warn">${icon("warn", 16)}<span>撤销后该分享链接将立即失效，其他人无法再通过此链接查看流程图。</span></div>`,
        submitLabel: "确认撤销",
        danger: true,
        async onSubmit() {
          await api.revokeShareLink(diagramId, linkId);
          manualCopy = "";
          await refreshAndRender("分享链接已撤销");
        },
      });
    }

    if (cmd === "remove-member") {
      const memberId = btn.dataset.memberId;
      openModal({
        title: "移除协作者",
        body: `<div class="callout callout--warn">${icon("warn", 16)}<span>移除后该用户将立即失去对此流程图的查看与保存权限。</span></div>`,
        submitLabel: "确认移除",
        danger: true,
        async onSubmit() {
          await api.removeCollaborator(diagramId, memberId);
          await refreshAndRender("已移除协作者");
        },
      });
    }
  });

  try {
    await loadShareData({ skipDiagramFetch: true });
    document.body.append(dialog);
    renderDialog();
    dialog.showModal();
  } catch (e) {
    toast(e.message);
  }
}
