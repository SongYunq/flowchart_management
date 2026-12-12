import {
  activeLinkCount,
  cleanupExpiredSnapshots,
  contentBytes,
  diagramContent,
  getAccess,
  hasPermission,
  linkStatus,
  logAction,
  newId,
  readState,
  revokeLinks,
  updateState,
} from "./store.js";
import { escapeHtml as html, icon, openModal, timestamp } from "./ui.js";

const nodeKinds = {
  start: "开始",
  process: "处理",
  decision: "判断",
  io: "输入",
  end: "结束",
};

const nodeFullNames = {
  start: "开始节点",
  process: "处理步骤",
  decision: "条件判断",
  io: "输入 / 输出",
  end: "结束节点",
};

// 明亮现代矢量节点配色（高对比、极清透）
const palette = {
  teal: ["#f0fdfa", "#14b8a6", "#115e59"],
  cobalt: ["#eff6ff", "#3b82f6", "#1e40af"],
  blue: ["#eff6ff", "#3b82f6", "#1e40af"],
  amber: ["#fffbeb", "#f59e0b", "#92400e"],
  terracotta: ["#fff1f2", "#f43f5e", "#9f1239"],
  rose: ["#fff1f2", "#f43f5e", "#9f1239"],
  indigo: ["#eef2ff", "#6366f1", "#3730a3"],
  slate: ["#f5f3ff", "#8b5cf6", "#5b21b6"],
  violet: ["#f5f3ff", "#8b5cf6", "#5b21b6"],
};

function nodePos(node) {
  return { x: 86 + 5.48 * Number(node.x), y: 50 + 3.6 * Number(node.y) };
}

function nodeBox(kind) {
  if (kind === "decision") return { w: 120, h: 66 };
  if (kind === "start" || kind === "end") return { w: 102, h: 40 };
  return { w: 118, h: 44 };
}

function drawNode(node, theme, { interactive, selected, labels }) {
  const { x, y } = nodePos(node);
  const { w, h } = nodeBox(node.kind);
  const [fill, stroke, textInk] =
    node.kind === "decision"
      ? palette.amber
      : node.kind === "start" || node.kind === "end"
        ? ["#ecfdf5", "#10b981", "#065f46"]
        : node.kind === "io"
          ? palette.cobalt
          : (palette[theme] ?? palette.cobalt);

  const shape =
    node.kind === "decision"
      ? `<polygon class="node-shape" points="0,-${h / 2} ${w / 2},0 0,${h / 2} -${w / 2},0"/>`
      : node.kind === "io"
        ? `<polygon class="node-shape" points="${-w / 2 + 12},-${h / 2} ${w / 2},-${h / 2} ${w / 2 - 12},${h / 2} -${w / 2},${h / 2}"/>`
        : `<rect class="node-shape" x="${-w / 2}" y="${-h / 2}" width="${w}" height="${h}" rx="${node.kind === "process" ? 11 : 20}"/>`;

  const chars = Array.from(node.label || nodeFullNames[node.kind] || "步骤");
  const limit = node.kind === "decision" ? 5 : 7;
  const label = chars.length > limit ? `${chars.slice(0, limit).join("")}…` : chars.join("");
  const isSelected = selected === node.id;

  return `<g class="graph-node" transform="translate(${x} ${y})"${
    interactive
      ? ` data-node-id="${html(node.id)}" tabindex="0" role="button" aria-label="${html(node.label || nodeFullNames[node.kind])}" aria-pressed="${isSelected}"`
      : ""
  }>
    <title>${html(node.label || nodeFullNames[node.kind])}</title>
    <g fill="${fill}" stroke="${isSelected ? "#121316" : stroke}" stroke-width="${isSelected ? 2.4 : 1.6}">${shape}</g>
    ${
      isSelected
        ? `<rect x="${-w / 2 - 6}" y="${-h / 2 - 6}" width="${w + 12}" height="${h + 12}" rx="${node.kind === "decision" ? 6 : 15}" fill="none" stroke="#2563eb" stroke-width="1.35" stroke-dasharray="4 3"/>`
        : ""
    }
    ${
      labels
        ? `<text x="0" y="0" dominant-baseline="central" text-anchor="middle" fill="${textInk}" font-size="13.5" font-weight="600">${html(label)}</text>`
        : `<line x1="-18" y1="0" x2="18" y2="0" stroke="${stroke}" stroke-width="3" stroke-linecap="round"/>`
    }
  </g>`;
}

function drawEdge(from, to, label, labels) {
  const origin = nodePos(from);
  const end = nodePos(to);
  const dx = end.x - origin.x;
  const dy = end.y - origin.y;
  const distance = Math.hypot(dx, dy);
  if (!distance) return "";
  const ux = dx / distance;
  const uy = dy / distance;

  function boundary(node) {
    const { w, h } = nodeBox(node.kind);
    if (node.kind === "decision") {
      return 1 / (Math.abs(ux) / (w / 2) + Math.abs(uy) / (h / 2));
    }
    return Math.min(w / 2 / Math.max(Math.abs(ux), 0.001), h / 2 / Math.max(Math.abs(uy), 0.001));
  }

  const a = boundary(from) + 4;
  const b = boundary(to) + 4;
  if (a + b >= distance) return "";
  const sx = origin.x + ux * a;
  const sy = origin.y + uy * a;
  const tx = end.x - ux * b;
  const ty = end.y - uy * b;
  const ax = tx - ux * 7.5;
  const ay = ty - uy * 7.5;
  const mx = (sx + tx) / 2;
  const my = (sy + ty) / 2;

  const labelMarkup =
    label && labels
      ? `<g aria-hidden="true">
          <rect x="${mx - 17}" y="${my - 10}" width="34" height="20" rx="10" fill="#ffffff" stroke="rgba(18,19,22,0.12)" stroke-width="1"/>
          <text x="${mx}" y="${my}" fill="#4a4f59" font-size="11.5" font-weight="600" text-anchor="middle" dominant-baseline="central">${html(label)}</text>
        </g>`
      : "";

  return `<g fill="none" stroke="#94a3b8" stroke-width="1.65" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
    <path d="M${sx} ${sy}L${tx} ${ty}M${ax - uy * 4} ${ay + ux * 4}L${tx} ${ty}L${ax + uy * 4} ${ay - ux * 4}"/>
  </g>${labelMarkup}`;
}

export function renderDiagramPreview(content, theme, options = {}) {
  const { interactive = false, selected, labels = true, compact = false, accessible = false } = options;
  const nodes = content?.nodes || [];
  const map = new Map(nodes.map((node) => [node.id, node]));
  const edges = (content?.edges || [])
    .map((edge) => {
      const from = map.get(edge.from);
      const to = map.get(edge.to);
      return from && to ? drawEdge(from, to, edge.label, labels) : "";
    })
    .join("");

  let viewBox = "0 0 720 460";
  if (compact && nodes.length) {
    const pts = nodes.map(nodePos);
    const left = Math.min(...pts.map((p) => p.x)) - 86;
    const right = Math.max(...pts.map((p) => p.x)) + 86;
    const top = Math.min(...pts.map((p) => p.y)) - 48;
    const bottom = Math.max(...pts.map((p) => p.y)) + 48;
    viewBox = `${left} ${top} ${Math.max(240, right - left)} ${Math.max(140, bottom - top)}`;
  }

  const accessibility = interactive
    ? 'role="group" aria-label="流程图画布"'
    : accessible
      ? `role="img" aria-label="${html(`流程图：${nodes.map((n) => n.label).join("、")}`)}"`
      : 'aria-hidden="true"';

  return `<svg xmlns="http://www.w3.org/2000/svg" class="graph-svg" viewBox="${viewBox}" ${accessibility} font-family="-apple-system, BlinkMacSystemFont, PingFang SC, Microsoft YaHei, sans-serif">
    ${edges}${nodes.map((node) => drawNode(node, theme, { interactive, selected, labels })).join("")}
  </svg>`;
}

function canvasPlaceholder(symbol, title, desc, cta = "") {
  return `<div style="text-align:center;max-width:340px;display:grid;justify-items:center;gap:10px;padding:24px;">
    <span class="empty-orb">${icon(symbol, 22)}</span>
    <h2 style="font-size:17px;font-weight:640;letter-spacing:-0.02em;">${html(title)}</h2>
    <p style="font-size:13.5px;color:var(--ink-muted);line-height:1.6;">${html(desc)}</p>
    ${cta ? `<div style="margin-top:6px;">${cta}</div>` : ""}
  </div>`;
}

function chartMarkup(content, theme, options) {
  if (typeof content?.xml === "string") {
    return canvasPlaceholder(
      "files",
      "已保留原始 .drawio 文件",
      "本原型已原样存储导入的 XML 文件，支持直接下载原文件；完整图形渲染将在接入 draw.io 内核后呈现。",
    );
  }
  if (!content?.nodes?.length) {
    return options.interactive
      ? canvasPlaceholder(
          "flow",
          "画布准备就绪",
          "从左侧悬浮元件栏添加节点，自由拖动排布，或一键插入示例流程图体验编辑与版本回滚。",
          `<button type="button" class="btn btn-primary" data-ed-action="sample">${icon("plus", 15)}<span>插入示例流程图</span></button>`,
        )
      : canvasPlaceholder("flow", "当前版本为空白画布", "该版本未包含任何图形节点。");
  }
  return renderDiagramPreview(content, theme, options);
}

function permittedDiagram(state, diagramId, accountId, permission) {
  const account = state.accounts.find((c) => c.id === accountId);
  const diagram = state.diagrams.find((c) => c.id === diagramId);
  const access = getAccess(diagram, account);
  if (!access) throw new Error("该流程图已不可用，或你的访问权限已变更。");
  const required =
    permission === "edit"
      ? access === "owner"
        ? "diagram.edit_own"
        : "diagram.edit_shared"
      : permission;
  const ownerOnly = permission !== "edit" && permission !== "diagram.create";
  if ((ownerOnly ? access !== "owner" : access === "view") || !hasPermission(state, account, required)) {
    throw new Error("当前账号无权执行此操作。");
  }
  return { diagram, account };
}

function withDiagram(diagramId, accountId, permission, callback) {
  return updateState((state) => {
    const allowed = permittedDiagram(state, diagramId, accountId, permission);
    return callback(allowed.diagram, state, allowed.account);
  });
}

function appendVersion(diagram, state, account, content, operation) {
  const now = new Date().toISOString();
  const number = (diagram.versions[0]?.number || 0) + 1;
  diagram.versions.unshift({
    number,
    createdAt: now,
    authorId: account.id,
    content: structuredClone(content),
  });
  diagram.versions = diagram.versions.slice(0, 20);
  diagram.updatedAt = now;
  diagram.bytes = contentBytes(content);
  logAction(state, account.id, operation, diagram.title);
  return { diagram, number };
}

function drawioXml(content) {
  const nodes = (content.nodes || [])
    .map((node) => {
      const { x, y } = nodePos(node);
      const { w, h } = nodeBox(node.kind);
      const style =
        {
          start: "rounded=1;arcSize=50;",
          end: "rounded=1;arcSize=50;",
          decision: "rhombus;",
          io: "shape=parallelogram;",
        }[node.kind] || "rounded=1;";
      return `<mxCell id="n-${html(node.id)}" value="${html(node.label)}" style="${style}whiteSpace=wrap;html=0;" vertex="1" parent="1"><mxGeometry x="${x - w / 2}" y="${y - h / 2}" width="${w}" height="${h}" as="geometry"/></mxCell>`;
    })
    .join("");
  const edges = (content.edges || [])
    .map(
      (edge, idx) =>
        `<mxCell id="e-${idx}" value="${html(edge.label || "")}" style="endArrow=classic;html=0;" edge="1" parent="1" source="n-${html(edge.from)}" target="n-${html(edge.to)}"><mxGeometry relative="1" as="geometry"/></mxCell>`,
    )
    .join("");
  return `<mxfile><diagram name="第 1 页"><mxGraphModel grid="${content.grid ? 1 : 0}"><root><mxCell id="0"/><mxCell id="1" parent="0"/>${nodes}${edges}</root></mxGraphModel></diagram></mxfile>`;
}

async function exportDiagramFile(diagram, content, type) {
  let blob;
  if (type === "drawio") {
    blob = new Blob([content.xml ?? drawioXml(content)], { type: "application/xml;charset=utf-8" });
  } else {
    const svg = renderDiagramPreview(content, diagram.theme).replace(
      "<svg ",
      '<svg width="720" height="460" ',
    );
    blob = new Blob([svg], { type: "image/svg+xml;charset=utf-8" });
    if (type === "png") {
      const svgUrl = URL.createObjectURL(blob);
      try {
        const img = new Image();
        img.src = svgUrl;
        await img.decode();
        const canvas = document.createElement("canvas");
        canvas.width = 1440;
        canvas.height = 920;
        const c2d = canvas.getContext("2d");
        c2d.fillStyle = "#ffffff";
        c2d.fillRect(0, 0, canvas.width, canvas.height);
        c2d.drawImage(img, 0, 0, canvas.width, canvas.height);
        blob = await new Promise((resolve) => canvas.toBlob(resolve, "image/png"));
      } finally {
        URL.revokeObjectURL(svgUrl);
      }
      if (!blob) throw new Error("无法生成 PNG 图像。");
    }
  }
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = `${diagram.title}.${type}`;
  document.body.append(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

function openExportDialog(diagram, content, toast) {
  const imported = typeof content.xml === "string";
  const node = openModal({
    title: "导出流程图",
    subtitle: `${diagram.title} · 导出最近已保存的版本`,
    hideFooter: true,
    body: `<p class="field-hint">${
      imported
        ? "当前图为导入的原始源文件，可直接下载 .drawio 原文件。"
        : "PNG 与 SVG 在浏览器端本地生成，.drawio 导出原始图形 XML。"
    }</p>
    <div style="display:grid;grid-template-columns:repeat(3,1fr);gap:10px;">
      <button type="button" class="btn btn-secondary" style="height:68px;border-radius:16px;flex-direction:column;" data-export="png" ${imported ? "disabled" : ""}>
        ${icon("download", 16)}<strong>PNG 图片</strong>
      </button>
      <button type="button" class="btn btn-secondary" style="height:68px;border-radius:16px;flex-direction:column;" data-export="svg" ${imported ? "disabled" : ""}>
        ${icon("download", 16)}<strong>SVG 矢量</strong>
      </button>
      <button type="button" class="btn btn-secondary" style="height:68px;border-radius:16px;flex-direction:column;" data-export="drawio">
        ${icon("download", 16)}<strong>.drawio</strong>
      </button>
    </div>`,
  });

  node.addEventListener("click", async (event) => {
    const btn = event.target.closest("[data-export]");
    if (!btn || btn.disabled) return;
    const type = btn.dataset.export;
    try {
      await exportDiagramFile(diagram, content, type);
      node.close();
      toast(`已导出 ${diagram.title}.${type}`);
    } catch {
      const err = node.querySelector(".form-error");
      err.textContent = "导出失败，请稍后重试。";
      err.hidden = false;
    }
  });
}

export function mountEditor(root, ctx) {
  const { account, mode, navigate, toast } = ctx;
  let diagram = ctx.diagram;
  let draft = structuredClone(
    ctx.content ?? (diagram ? diagramContent(diagram) : { nodes: [], edges: [], grid: true }),
  );
  let basedOn = diagram?.versions[0]?.number || 0;
  let dirty = false;
  let historyOpen = false;
  let selectedVersion = null;
  let selectedNodeId = null;
  let zoom = 100;
  let drag = null;

  const initState = readState();
  const canCreate = mode === "edit" && hasPermission(initState, account, "diagram.create");
  const isOwner = mode === "edit" && getAccess(diagram, account) === "owner";
  const canShare =
    isOwner &&
    (hasPermission(initState, account, "diagram.share") ||
      hasPermission(initState, account, "diagram.transfer"));

  function renderInspector(selected, canMutate) {
    const otherNodes = selected ? draft.nodes.filter((n) => n.id !== selected.id) : [];
    const outgoing = selected ? draft.edges.filter((e) => e.from === selected.id) : [];

    return `<aside class="ed-inspector">
      <div>
        <div class="ed-panel-head"><span>绘图原型</span></div>
        <p class="field-hint" style="margin-bottom:10px;">选择一种图形添加节点，拖动节点调整位置。</p>
        <div class="ed-shapes">
          ${Object.entries(nodeFullNames)
            .map(([kind, fullLabel]) => {
              const mod =
                kind === "start" || kind === "end"
                  ? " shape-mini--terminal"
                  : kind === "decision"
                    ? " shape-mini--decision"
                    : kind === "io"
                      ? " shape-mini--io"
                      : " shape-mini--process";
              return `<button type="button" class="shape-btn" data-ed-action="add" data-kind="${kind}" ${canMutate ? "" : "disabled"}>
                <span class="shape-mini${mod}" aria-hidden="true"></span>
                <span>${html(fullLabel)}</span>
              </button>`;
            })
            .join("")}
        </div>
      </div>

      <div class="ed-panel-sep"></div>

      <div>
        <div class="ed-panel-head"><span>节点属性</span></div>
        ${
          selected && canMutate
            ? `<div class="inspector-form">
                <label class="field">
                  <span class="field-label">节点文字</span>
                  <input class="input" style="height:36px;" name="node-label" type="text" maxlength="40" value="${html(selected.label)}">
                </label>
                <label class="field">
                  <span class="field-label">图形</span>
                  <select class="select" style="height:36px;" name="node-kind">
                    ${Object.entries(nodeFullNames)
                      .map(([k, l]) => `<option value="${k}" ${k === selected.kind ? "selected" : ""}>${html(l)}</option>`)
                      .join("")}
                  </select>
                </label>
                ${
                  otherNodes.length
                    ? `<div class="field">
                        <span class="field-label">添加连线至</span>
                        <div style="display:flex;gap:5px;">
                          <select class="select" name="connect-target" style="height:34px;font-size:12.5px;">
                            <option value="">选择目标节点…</option>
                            ${otherNodes.map((n) => `<option value="${html(n.id)}">${html(n.label || nodeFullNames[n.kind])}</option>`).join("")}
                          </select>
                          <button type="button" class="btn btn-secondary btn-sm" style="height:34px;" data-ed-action="connect" title="添加连线">${icon("connect", 14)}</button>
                        </div>
                        <input class="input" style="height:32px;font-size:12px;" name="connect-label" maxlength="10" placeholder="分支标注（可选，如 是/否）">
                      </div>`
                    : ""
                }
                ${
                  outgoing.length
                    ? `<div class="field">
                        <span class="field-label">已出发连线</span>
                        <div class="edge-chips">
                          ${outgoing
                            .map((edge) => {
                              const target = draft.nodes.find((n) => n.id === edge.to);
                              return `<div class="edge-chip-row">
                                <span style="overflow:hidden;text-overflow:ellipsis;white-space:nowrap;">→ ${html(target?.label || "节点")}${edge.label ? ` (${html(edge.label)})` : ""}</span>
                                <button type="button" class="btn-icon btn-ghost btn-sm" style="width:22px;height:22px;" data-ed-action="remove-edge" data-edge-index="${draft.edges.indexOf(edge)}" aria-label="删除连线">${icon("close", 12)}</button>
                              </div>`;
                            })
                            .join("")}
                        </div>
                      </div>`
                    : ""
                }
                <button type="button" class="btn btn-danger-ghost btn-sm" style="justify-content:flex-start;" data-ed-action="remove-node">
                  ${icon("trash", 14)}<span>移除节点</span>
                </button>
              </div>`
            : `<p class="field-hint">选择画布中的节点查看或修改属性。</p>`
        }
      </div>
    </aside>`;
  }

  function renderHistoryDrawer() {
    const accounts = readState().accounts;
    return `<aside class="ed-history" aria-label="历史版本">
      <div>
        <div class="ed-panel-head">
          <span>历史版本 <span class="mono" style="color:var(--ink-muted);font-weight:500;">${diagram.versions.length}/20</span></span>
          <button type="button" class="btn-icon btn-ghost btn-sm" data-ed-action="history" aria-label="关闭历史版本">${icon("close", 15)}</button>
        </div>
        <p class="field-hint" style="margin-bottom:12px;">每次保存生成一版，保留最近 20 版。回滚会生成新版本，不销毁历史。</p>
        <div class="version-list">
          ${
            diagram.versions.length
              ? diagram.versions
                  .map((v, idx) => {
                    const author = accounts.find((u) => u.id === v.authorId);
                    const active = selectedVersion?.number === v.number;
                    return `<button type="button" class="version-card" data-ed-action="preview-version" data-number="${v.number}" aria-pressed="${active}">
                      <div class="version-card-top">
                        <strong class="mono">第 ${v.number} 版</strong>
                        ${idx === 0 ? `<span class="badge badge--good">当前</span>` : active ? `<span class="badge badge--warn">预览中</span>` : ""}
                      </div>
                      <small class="mono">${timestamp(v.createdAt)}</small>
                      <small>${html(author?.name ?? "原账号")} · ${v.content?.nodes?.length ?? 0} 个节点</small>
                    </button>`;
                  })
                  .join("")
              : `<p class="field-hint">还没有保存记录。</p>`
          }
        </div>
      </div>
      ${
        selectedVersion && selectedVersion.number !== diagram.versions[0]?.number
          ? `<button type="button" class="btn btn-primary" data-ed-action="restore">${icon("restore", 15)}<span>回滚到这个版本</span></button>`
          : ""
      }
    </aside>`;
  }

  function render() {
    const readonly = mode !== "edit";
    const selected = draft.nodes.find((n) => n.id === selectedNodeId);
    const display = selectedVersion?.content || draft;
    const viewingDraft = !readonly && !selectedVersion;
    const canMutate = viewingDraft && typeof draft.xml !== "string";
    const safeZoom = Math.max(50, Math.min(180, zoom));
    const latestState = readState();
    const persisted = latestState.diagrams.find((d) => d.id === diagram?.id);
    const shareCount = persisted ? activeLinkCount(persisted) + persisted.collaborators.length : 0;

    const statusBadge = readonly
      ? `<span class="badge badge--accent">${icon("eye", 12)}<span>${html(ctx.readonlyLabel || "只读预览")}</span></span>`
      : selectedVersion
        ? `<span class="badge badge--warn">预览第 ${selectedVersion.number} 版</span>`
        : dirty
          ? `<span class="badge badge--warn badge-dot">有未保存的修改</span>`
          : basedOn
            ? `<span class="badge badge--good badge-dot">已保存 · 版本 ${basedOn}</span>`
            : `<span class="badge">尚未保存</span>`;

    const leftNav =
      mode === "guest"
        ? `<span class="brand-orb">${icon("logo", 17)}</span>`
        : `<button type="button" class="btn btn-secondary btn-sm" data-ed-action="back">${icon("back", 14)}<span>返回工作台</span></button>`;

    const rightControls = readonly
      ? `<span class="badge">${icon("eye", 13)}<span>只读</span></span>`
      : `<button type="button" class="btn btn-secondary btn-sm"${historyOpen ? ' style="border-color:var(--obsidian);background:var(--bg-subtle);"' : ""} data-ed-action="history">
           ${icon("clock", 14)}<span>历史版本</span>
         </button>
         ${canCreate ? `<button type="button" class="btn btn-secondary btn-sm" data-ed-action="copy">${icon("copy", 14)}<span>另存为副本</span></button>` : ""}
         <button type="button" class="btn btn-secondary btn-sm" data-ed-action="export">${icon("download", 14)}<span>导出</span></button>
         ${
           canShare
             ? `<button type="button" class="btn btn-secondary btn-sm" data-ed-action="share">
                  ${icon("link", 14)}<span>分享</span>${shareCount ? `<span class="badge badge--accent badge--mono">${shareCount}</span>` : ""}
                </button>`
             : ""
         }
         <button type="button" class="btn btn-primary btn-sm" style="padding:0 16px;" data-ed-action="save" ${selectedVersion ? "disabled" : ""}>
           ${icon("save", 14)}<span>保存</span>
         </button>`;

    const mainClass = readonly
      ? "ed-main ed-main--readonly"
      : historyOpen
        ? "ed-main ed-main--with-history"
        : "ed-main";

    root.innerHTML = `<section class="ed-page">
      <header class="ed-header">
        ${leftNav}
        <span class="ed-divider"></span>
        <div class="ed-header-title">
          <h1>${html(diagram?.title || "流程图")}</h1>
          ${statusBadge}
        </div>
        <div class="ed-header-actions">${rightControls}</div>
      </header>

      ${
        selectedVersion
          ? `<div class="ed-banner">
              <span>正在预览第 <strong>${selectedVersion.number}</strong> 版</span>
              <button type="button" class="btn btn-secondary btn-sm" data-ed-action="return-current">返回当前图</button>
              ${
                selectedVersion.number !== diagram.versions[0]?.number
                  ? `<button type="button" class="btn btn-primary btn-sm" data-ed-action="restore">${icon("restore", 13)}<span>回滚到此版本</span></button>`
                  : ""
              }
            </div>`
          : ""
      }

      <div class="${mainClass}">
        ${readonly ? "" : renderInspector(selected, canMutate)}
        <div class="ed-stage-wrap" data-grid="${Boolean(display.grid)}">
          <div class="ed-stage">
            <div class="ed-sheet">
              <div class="graph-viewport" style="--ed-zoom:${safeZoom / 100};">
                ${chartMarkup(display, diagram.theme, { interactive: canMutate, selected: selectedNodeId, accessible: true })}
              </div>
            </div>
          </div>
          <div class="ed-stage-tools" aria-label="画布工具">
            <button type="button" class="btn-icon" data-ed-action="zoom-out" aria-label="缩小" title="缩小">${icon("minus", 14)}</button>
            <button type="button" class="btn dock-zoom" data-ed-action="zoom-reset" title="点击重置为 100%">${safeZoom}%</button>
            <button type="button" class="btn-icon" data-ed-action="zoom-in" aria-label="放大" title="放大">${icon("plus", 14)}</button>
            ${
              viewingDraft
                ? `<span class="ed-divider" style="height:16px;margin-inline:2px;"></span>
                   <button type="button" class="btn btn-sm dock-grid" data-ed-action="toggle-grid" aria-pressed="${Boolean(draft.grid)}">
                     ${icon("canvasGrid", 14)}<span>网格</span>
                   </button>`
                : ""
            }
          </div>
        </div>
        ${historyOpen && !readonly ? renderHistoryDrawer() : ""}
      </div>
    </section>`;
  }

  function adopt(next) {
    diagram = next.diagram;
    basedOn = next.number;
    draft = structuredClone(diagramContent(diagram));
    dirty = false;
    selectedVersion = null;
    render();
  }

  function save(expected = basedOn) {
    const result = withDiagram(diagram.id, account.id, "edit", (latest, model, actor) => {
      const currentNum = latest.versions[0]?.number || 0;
      if (expected !== currentNum) return { conflict: true, diagram: latest, number: currentNum };
      return appendVersion(latest, model, actor, draft, "保存流程图");
    });

    if (result.conflict) {
      const dialog = openModal({
        title: "检测到版本保存冲突",
        subtitle: `当前画布基于 v${expected}，系统最新已保存至 v${result.number}。`,
        hideFooter: true,
        body: `<div class="callout callout--warn">${icon("warn", 16)}<span>为防止静默覆盖他人修改，请选择放弃本次修改并重新加载最新版，或确认覆盖保存为新版本。</span></div>
          <div style="display:flex;justify-content:flex-end;gap:8px;margin-top:4px;">
            <button type="button" class="btn btn-secondary" data-conflict="discard">放弃修改并载入 v${result.number}</button>
            <button type="button" class="btn btn-danger" data-conflict="overwrite">覆盖并保存新版本</button>
          </div>`,
      });
      dialog.addEventListener("click", (event) => {
        const choice = event.target.closest("[data-conflict]")?.dataset.conflict;
        if (!choice) return;
        dialog.close();
        if (choice === "discard") {
          adopt(result);
          toast(`已放弃修改并载入 v${result.number}`);
        } else if (choice === "overwrite") {
          try {
            save(result.number);
          } catch (error) {
            toast(error.message);
          }
        }
      });
      return;
    }

    adopt(result);
    toast(`已保存为 v${result.number}，封面预览已自动更新`);
  }

  function addNode(kind) {
    const from = draft.nodes.find((n) => n.id === selectedNodeId) || draft.nodes.at(-1);
    let x = from?.x ?? 50;
    let y = from ? from.y + 20 : 14;
    if (y > 92) {
      x = x > 68 ? 24 : x + 22;
      y = 14;
    }
    const node = { id: newId(), label: nodeFullNames[kind], kind, x, y };
    if (from) draft.edges.push({ from: from.id, to: node.id });
    draft.nodes.push(node);
    selectedNodeId = node.id;
    dirty = true;
    render();
    root.querySelector('[name="node-label"]')?.focus();
  }

  function insertSample() {
    const nodes = [
      { id: newId(), label: "开始", kind: "start", x: 16, y: 50 },
      { id: newId(), label: "提交方案", kind: "process", x: 38, y: 50 },
      { id: newId(), label: "校验通过？", kind: "decision", x: 61, y: 50 },
      { id: newId(), label: "正式发布", kind: "end", x: 86, y: 26 },
      { id: newId(), label: "退回修订", kind: "process", x: 86, y: 74 },
    ];
    draft.nodes = nodes;
    draft.edges = [
      { from: nodes[0].id, to: nodes[1].id },
      { from: nodes[1].id, to: nodes[2].id },
      { from: nodes[2].id, to: nodes[3].id, label: "是" },
      { from: nodes[2].id, to: nodes[4].id, label: "否" },
    ];
    selectedNodeId = nodes[1].id;
    dirty = true;
    render();
  }

  function copyFromEditor() {
    openModal({
      title: "另存为个人副本",
      subtitle: "副本基于当前已保存内容生成，归你所有并存放于根目录。",
      body: `<div class="callout">${icon("info", 16)}<span>副本为独立私有流程图，修改或删除副本均不影响原图。</span></div>`,
      submitLabel: "创建副本",
      onSubmit() {
        const created = withDiagram(diagram.id, account.id, "diagram.create", (latest, model, actor) => {
          const content = structuredClone(diagramContent(latest));
          const now = new Date().toISOString();
          const result = {
            id: newId(),
            title: `${latest.title} 副本`,
            ownerId: actor.id,
            creatorId: actor.id,
            folderId: null,
            createdAt: now,
            updatedAt: now,
            deletedAt: null,
            theme: latest.theme,
            bytes: contentBytes(content),
            grid: content.grid ?? true,
            collaborators: [],
            links: [],
            versions: latest.versions.length
              ? [{ number: 1, createdAt: now, authorId: actor.id, content }]
              : [],
          };
          model.diagrams.unshift(result);
          logAction(model, actor.id, "复制流程图", result.title);
          return result;
        });
        navigate(`editor/${created.id}`);
        toast("已创建个人副本并打开");
      },
    });
  }

  function onClick(event) {
    const nodeEl = event.target.closest("[data-node-id]");
    if (nodeEl && mode === "edit" && !selectedVersion) {
      if (nodeEl.dataset.nodeId !== selectedNodeId) {
        selectedNodeId = nodeEl.dataset.nodeId;
        render();
      }
      return;
    }

    const btn = event.target.closest("[data-ed-action]");
    if (!btn) {
      if (
        mode === "edit" &&
        selectedNodeId &&
        event.target.closest(".ed-stage") &&
        !event.target.closest(".ed-stage-tools")
      ) {
        selectedNodeId = null;
        render();
      }
      return;
    }
    if (btn.disabled) return;
    const cmd = btn.dataset.edAction;

    try {
      if (cmd === "back") {
        if (dirty) {
          openModal({
            title: "离开画布？",
            body: `<div class="callout callout--warn">${icon("warn", 16)}<span>你有尚未保存的修改，直接离开画布将丢失当前更改。</span></div>`,
            submitLabel: "放弃修改并离开",
            danger: true,
            onSubmit() {
              navigate("mine");
            },
          });
        } else {
          navigate("mine");
        }
        return;
      }

      if (cmd === "zoom-out") { zoom = Math.max(50, zoom - 10); render(); return; }
      if (cmd === "zoom-in") { zoom = Math.min(180, zoom + 10); render(); return; }
      if (cmd === "zoom-reset") { zoom = 100; render(); return; }
      if (cmd === "deselect") { selectedNodeId = null; render(); return; }

      if (mode !== "edit") return;

      if (cmd === "history") {
        historyOpen = !historyOpen;
        selectedVersion = null;
        if (historyOpen) {
          diagram = permittedDiagram(readState(), diagram.id, account.id, "edit").diagram;
        }
        render();
      }
      if (cmd === "preview-version") {
        selectedVersion = diagram.versions.find((v) => v.number === Number(btn.dataset.number)) ?? null;
        render();
      }
      if (cmd === "return-current") {
        selectedVersion = null;
        render();
      }
      if (cmd === "restore" && selectedVersion) {
        const targetNum = selectedVersion.number;
        openModal({
          title: `回滚至第 ${targetNum} 版`,
          body: `<div class="callout callout--accent">${icon("info", 16)}<span>系统将以 v${targetNum} 的内容生成一个新的当前版本，不销毁任何仍保留的历史记录（最近 20 版）。${dirty ? "当前未保存修改将被覆盖。" : ""}</span></div>`,
          submitLabel: "确认回滚",
          onSubmit() {
            const result = withDiagram(diagram.id, account.id, "edit", (latest, model, actor) => {
              const version = latest.versions.find((item) => item.number === targetNum);
              if (!version) throw new Error("该版本已不在保留历史内。");
              return appendVersion(latest, model, actor, version.content, "回滚流程图");
            });
            adopt(result);
            toast(`已回滚至 v${targetNum}，生成新版本 v${result.number}`);
          },
        });
      }
      if (cmd === "toggle-grid") {
        draft.grid = !draft.grid;
        dirty = true;
        render();
      }
      if (cmd === "sample") insertSample();
      if (cmd === "add" && nodeKinds[btn.dataset.kind]) addNode(btn.dataset.kind);
      if (cmd === "connect" && selectedNodeId) {
        const targetId = root.querySelector('[name="connect-target"]')?.value;
        const edgeLabel = root.querySelector('[name="connect-label"]')?.value?.trim() || "";
        if (!targetId) {
          toast("请先选择要连接的目标节点");
          return;
        }
        if (!draft.edges.some((e) => e.from === selectedNodeId && e.to === targetId)) {
          draft.edges.push(edgeLabel ? { from: selectedNodeId, to: targetId, label: edgeLabel } : { from: selectedNodeId, to: targetId });
          dirty = true;
          render();
        }
      }
      if (cmd === "remove-edge") {
        const idx = Number(btn.dataset.edgeIndex);
        if (Number.isInteger(idx) && idx >= 0) {
          draft.edges.splice(idx, 1);
          dirty = true;
          render();
        }
      }
      if (cmd === "remove-node" && selectedNodeId) {
        draft.nodes = draft.nodes.filter((n) => n.id !== selectedNodeId);
        draft.edges = draft.edges.filter((e) => e.from !== selectedNodeId && e.to !== selectedNodeId);
        selectedNodeId = null;
        dirty = true;
        render();
      }
      if (cmd === "save") save();
      if (cmd === "copy") copyFromEditor();
      if (cmd === "export") {
        if (!basedOn) {
          toast("请先保存至少一个版本后再导出");
          return;
        }
        const { diagram: latest } = permittedDiagram(readState(), diagram.id, account.id, "edit");
        openExportDialog(latest, diagramContent(latest), toast);
      }
      if (cmd === "share" && canShare) {
        openShareDialog(diagram.id, {
          ...ctx,
          render: () => {
            const state = readState();
            const latest = state.diagrams.find((item) => item.id === diagram.id);
            const current = state.accounts.find((item) => item.id === account.id);
            if (getAccess(latest, current) !== "owner") {
              navigate("mine");
            } else {
              diagram = latest;
              render();
            }
          },
        });
      }
    } catch (error) {
      toast(error.message);
    }
  }

  function onInput(event) {
    const node = draft.nodes.find((item) => item.id === selectedNodeId);
    if (mode !== "edit" || selectedVersion || !node) return;
    if (event.target.name === "node-label") node.label = event.target.value;
    else if (event.target.name === "node-kind") node.kind = event.target.value;
    else return;
    dirty = true;
    const viewport = root.querySelector(".graph-viewport");
    if (viewport) {
      viewport.innerHTML = renderDiagramPreview(draft, diagram.theme, {
        interactive: true,
        selected: selectedNodeId,
      });
    }
    const statusPill = root.querySelector(".ed-header-title .badge");
    if (statusPill) {
      statusPill.className = "badge badge--warn badge-dot";
      statusPill.textContent = "有未保存的修改";
    }
  }

  function onKey(event) {
    const nodeEl = event.target.closest("[data-node-id]");
    if (nodeEl && [" ", "Enter"].includes(event.key)) {
      event.preventDefault();
      selectedNodeId = nodeEl.dataset.nodeId;
      render();
      root.querySelector('[name="node-label"]')?.focus();
    }
    if (event.key === "Escape" && selectedNodeId) {
      selectedNodeId = null;
      render();
    }
    if (
      mode === "edit" &&
      !selectedVersion &&
      (event.ctrlKey || event.metaKey) &&
      event.key.toLowerCase() === "s"
    ) {
      event.preventDefault();
      try {
        save();
      } catch (error) {
        toast(error.message);
      }
    }
  }

  function onPointerDown(event) {
    const target = event.target.closest("[data-node-id]");
    if (!target || event.button !== 0 || mode !== "edit" || selectedVersion) return;
    const node = draft.nodes.find((item) => item.id === target.dataset.nodeId);
    const svg = target.ownerSVGElement;
    const inverse = svg?.getScreenCTM()?.inverse();
    if (!node || !inverse) return;
    drag = {
      target,
      node,
      inverse,
      x: event.clientX,
      y: event.clientY,
      pointer: event.pointerId,
      moved: false,
    };
  }

  function onPointerMove(event) {
    if (!drag || drag.pointer !== event.pointerId || !(event.buttons & 1)) return;
    if (!drag.moved && Math.hypot(event.clientX - drag.x, event.clientY - drag.y) < 4) return;
    drag.moved = true;
    const start = new DOMPoint(drag.x, drag.y).matrixTransform(drag.inverse);
    const pt = new DOMPoint(event.clientX, event.clientY).matrixTransform(drag.inverse);
    drag.dx = (pt.x - start.x) / 5.48;
    drag.dy = (pt.y - start.y) / 3.6;
    const after = nodePos({ x: drag.node.x + drag.dx, y: drag.node.y + drag.dy });
    drag.target.setAttribute("transform", `translate(${after.x} ${after.y})`);
  }

  function onPointerUp(event) {
    if (!drag || drag.pointer !== event.pointerId) return;
    if (drag.moved && event.type !== "pointercancel") {
      drag.node.x = Math.max(4, Math.min(96, drag.node.x + drag.dx));
      drag.node.y = Math.max(6, Math.min(94, drag.node.y + drag.dy));
      dirty = true;
      selectedNodeId = drag.node.id;
      render();
    } else if (drag.moved) {
      render();
    }
    drag = null;
  }

  render();
  root.onclick = onClick;
  root.oninput = onInput;
  root.onkeydown = onKey;
  root.onpointerdown = onPointerDown;
  root.onpointermove = onPointerMove;
  root.onpointerup = onPointerUp;
  root.onpointercancel = onPointerUp;

  return () => {
    root.onclick = root.oninput = root.onkeydown = null;
    root.onpointerdown = root.onpointermove = root.onpointerup = root.onpointercancel = null;
  };
}

function shareUrl(id) {
  return `${location.href.split("#")[0]}#/shared/${encodeURIComponent(id)}`;
}

export function openShareDialog(diagramId, ctx) {
  const { account, toast } = ctx;
  updateState((state) => cleanupExpiredSnapshots(state));
  const snapshot = readState();
  const actor = snapshot.accounts.find((u) => u.id === account.id);
  const opened = snapshot.diagrams.find((d) => d.id === diagramId);
  const canShare = hasPermission(snapshot, actor, "diagram.share");
  const canTransfer = hasPermission(snapshot, actor, "diagram.transfer");

  if (getAccess(opened, actor) !== "owner" || (!canShare && !canTransfer)) {
    toast("当前账号无权管理该图的分享或所有权设置。");
    return;
  }

  const dialog = document.createElement("dialog");
  dialog.className = "modal modal--wide";
  let activeTab = canShare ? "links" : "transfer";
  let manualCopy = "";
  let notice = "";
  let errMsg = "";

  const onHash = () => dialog.close();
  window.addEventListener("hashchange", onHash);
  dialog.addEventListener(
    "close",
    () => {
      window.removeEventListener("hashchange", onHash);
      dialog.remove();
    },
    { once: true },
  );

  function renderTabs(diagram) {
    return `<nav class="modal-tabs" aria-label="分享与授权选项卡">
      ${
        canShare
          ? `<button type="button" class="modal-tab" data-tab="links" aria-pressed="${activeTab === "links"}">分享链接 (${activeLinkCount(diagram)})</button>
             <button type="button" class="modal-tab" data-tab="people" aria-pressed="${activeTab === "people"}">协作者 (${diagram.collaborators.length})</button>`
          : ""
      }
      ${
        canTransfer
          ? `<button type="button" class="modal-tab" data-tab="transfer" aria-pressed="${activeTab === "transfer"}">转交所有权</button>`
          : ""
      }
    </nav>`;
  }

  function renderLinksPanel(diagram) {
    const statusMap = {
      active: ["有效", "badge--good badge-dot"],
      expired: ["已过期", ""],
      revoked: ["已撤销", ""],
    };
    const rows = diagram.links
      .map((link) => {
        const st = linkStatus(link);
        const [stText, stCls] = statusMap[st];
        const modeLabel = link.version === null ? "始终查看最新版" : `固定版本 v${link.version}`;
        return `<li class="share-item">
          <div class="share-item-main">
            <div class="share-item-title">
              <span>${modeLabel}</span>
              <span class="badge ${stCls}">${stText}</span>
            </div>
            <div class="share-item-meta num">
              ${link.expiresAt ? `${timestamp(link.expiresAt)} 到期` : "永久有效"} · 访问 ${link.visits} 次
            </div>
          </div>
          ${
            st === "active"
              ? `<div class="row-actions">
                  <a class="btn btn-secondary btn-sm" href="${html(shareUrl(link.id))}" target="_blank" rel="noopener">${icon("external", 13)}<span>预览</span></a>
                  <button type="button" class="btn btn-secondary btn-sm" data-sh-action="copy-link" data-link-id="${html(link.id)}">复制</button>
                  <button type="button" class="btn btn-danger-ghost btn-sm" data-sh-action="revoke" data-link-id="${html(link.id)}">撤销</button>
                </div>`
              : `<span class="field-hint">不可访问</span>`
          }
        </li>`;
      })
      .join("");

    return `<form class="share-builder" data-sh-form="create-link">
        <h3>创建只读分享链接</h3>
        ${
          diagram.versions.length
            ? `<p class="field-hint">同一张图可并存多条独立链接，按需指定最新版或锁定某历史版本。</p>
               <div class="form-row">
                 <label class="field">
                   <span class="field-label">查看模式</span>
                   <select class="select" name="mode">
                     <option value="latest">查看最新版</option>
                     <option value="fixed">查看固定版本</option>
                   </select>
                 </label>
                 <label class="field" data-sh-fixed hidden>
                   <span class="field-label">锁定版本</span>
                   <select class="select" name="version" disabled>
                     ${diagram.versions.map((v) => `<option value="${v.number}">第 ${v.number} 版</option>`).join("")}
                   </select>
                 </label>
                 <label class="field">
                   <span class="field-label">有效期</span>
                   <select class="select" name="expiry">
                     <option value="7">7 天有效</option>
                     <option value="1">1 天有效</option>
                     <option value="30">30 天有效</option>
                     <option value="none">不设期限</option>
                     <option value="custom">自定义到期时间</option>
                   </select>
                 </label>
                 <label class="field" data-sh-expiry hidden>
                   <span class="field-label">到期时间</span>
                   <input class="input" type="datetime-local" name="expires-at" disabled required>
                 </label>
                 <button type="submit" class="btn btn-primary" style="height:40px;">生成链接</button>
               </div>`
            : `<p class="field-hint">保存第一个版本后，即可生成只读分享链接。</p>`
        }
      </form>
      ${
        manualCopy
          ? `<label class="field"><span class="field-label">请手动复制链接</span><input class="input mono" name="manual-copy" readonly value="${html(manualCopy)}"></label>`
          : ""
      }
      ${rows ? `<ul class="share-list">${rows}</ul>` : `<p class="field-hint" style="text-align:center;padding:16px 0;">暂未创建分享链接。</p>`}`;
  }

  function renderPeoplePanel(diagram, state) {
    const linkedIds = new Set(diagram.collaborators.map((c) => c.accountId));
    const candidates = state.accounts.filter(
      (u) =>
        u.active &&
        u.roles.includes("User") &&
        !u.roles.includes("Admin") &&
        u.id !== diagram.ownerId &&
        !linkedIds.has(u.id),
    );

    const rows = diagram.collaborators
      .map((member) => {
        const user = state.accounts.find((u) => u.id === member.accountId);
        const name = user?.name || "原账号";
        return `<li class="share-item">
          <div class="person-cell">
            <span class="avatar">${html(name.slice(0, 1))}</span>
            <div class="share-item-main">
              <div class="share-item-title">${html(name)}</div>
              <div class="share-item-meta mono">@${html(user?.username || "—")}${user?.active ? "" : " · 已停用"}</div>
            </div>
          </div>
          <div class="row-actions">
            <select class="select" style="width:auto;height:32px;font-size:12.5px;border-radius:999px;" name="member-access" data-member-id="${html(member.accountId)}" aria-label="${html(name)} 的协作权限">
              <option value="view" ${member.access === "view" ? "selected" : ""}>仅查看</option>
              <option value="edit" ${member.access === "edit" ? "selected" : ""}>可编辑</option>
            </select>
            <button type="button" class="btn btn-danger-ghost btn-sm" data-sh-action="remove-member" data-member-id="${html(member.accountId)}">移除</button>
          </div>
        </li>`;
      })
      .join("");

    return `<form class="share-builder" data-sh-form="add-member">
        <h3>添加协作者</h3>
        ${
          candidates.length
            ? `<div class="form-row">
                <label class="field">
                  <span class="field-label">选择账号</span>
                  <select class="select" name="member" required>
                    <option value="">选择系统用户…</option>
                    ${candidates.map((u) => `<option value="${html(u.id)}">${html(u.name)}（@${html(u.username)}）</option>`).join("")}
                  </select>
                </label>
                <label class="field">
                  <span class="field-label">权限</span>
                  <select class="select" name="access">
                    <option value="view">仅查看</option>
                    <option value="edit">可编辑</option>
                  </select>
                </label>
                <button type="submit" class="btn btn-primary" style="height:40px;">添加</button>
              </div>`
            : `<p class="field-hint">当前没有其他可添加的普通用户账号。</p>`
        }
      </form>
      ${rows ? `<ul class="share-list">${rows}</ul>` : `<p class="field-hint" style="text-align:center;padding:16px 0;">暂未添加协作者，目前仅你可见。</p>`}`;
  }

  function renderTransferPanel(diagram, state) {
    const eligible = state.accounts.filter(
      (u) => u.active && u.roles.includes("User") && u.id !== diagram.ownerId,
    );
    return `<div class="callout callout--danger">
        ${icon("warn", 16)}
        <span><strong>所有权唯一且不可撤销：</strong>转交后接收者成为唯一所有者，你将降级为可编辑协作者，且此前创建的全部只读分享链接将立即永久失效。</span>
      </div>
      <form class="share-builder" data-sh-form="transfer">
        <h3>选择接收所有权的账号</h3>
        <div class="form-row">
          <label class="field">
            <span class="field-label">新所有者</span>
            <select class="select" name="recipient" required>
              <option value="">选择接收账号…</option>
              ${eligible.map((u) => `<option value="${html(u.id)}">${html(u.name)}（@${html(u.username)}）</option>`).join("")}
            </select>
          </label>
          <button type="submit" class="btn btn-danger" style="height:40px;">转交所有权</button>
        </div>
      </form>`;
  }

  function renderShare() {
    const state = readState();
    const diagram = state.diagrams.find((d) => d.id === diagramId);
    const current = state.accounts.find((u) => u.id === account.id);
    if (getAccess(diagram, current) !== "owner") {
      dialog.close();
      ctx.render?.();
      return false;
    }

    const panelBody =
      activeTab === "links"
        ? renderLinksPanel(diagram)
        : activeTab === "people"
          ? renderPeoplePanel(diagram, state)
          : renderTransferPanel(diagram, state);

    dialog.innerHTML = `<div class="modal-form">
      <header class="modal-head">
        <div class="modal-head-text">
          <h2>分享与协作者</h2>
          <p>${html(diagram.title)}</p>
        </div>
        <button type="button" class="btn-icon btn-ghost btn-sm" data-sh-close aria-label="关闭">${icon("close", 16)}</button>
      </header>
      ${renderTabs(diagram)}
      <div class="modal-body">
        ${panelBody}
        ${notice ? `<div class="callout callout--accent">${icon("check", 15)}<span>${html(notice)}</span></div>` : ""}
        ${errMsg ? `<p class="form-error" role="alert">${html(errMsg)}</p>` : ""}
      </div>
    </div>`;
    return true;
  }

  function mutate(change, msg, permission = "diagram.share") {
    withDiagram(diagramId, account.id, permission, change);
    notice = msg;
    errMsg = "";
    ctx.render?.();
  }

  dialog.addEventListener("change", (event) => {
    const field = event.target;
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
      box.querySelector("input").disabled = !show;
    }
    if (field.name === "member-access") {
      try {
        mutate((diagram, state, owner) => {
          const member = diagram.collaborators.find((m) => m.accountId === field.dataset.memberId);
          if (!member) throw new Error("该协作者已被移除。");
          member.access = field.value === "edit" ? "edit" : "view";
          logAction(state, owner.id, "调整协作权限", diagram.title);
        }, "协作权限已更新");
        renderShare();
      } catch (e) {
        errMsg = e.message;
        renderShare();
      }
    }
  });

  dialog.addEventListener("submit", (event) => {
    const form = event.target.closest("[data-sh-form]");
    if (!form) return;
    event.preventDefault();
    const values = new FormData(form);
    errMsg = "";
    notice = "";
    try {
      if (form.dataset.shForm === "create-link") {
        const now = new Date();
        const expiry = values.get("expiry");
        let expiresAt = null;
        if (expiry === "custom") {
          const parsed = new Date(String(values.get("expires-at")));
          if (!Number.isFinite(parsed.getTime()) || parsed <= now) {
            throw new Error("到期时间必须晚于当前时间。");
          }
          expiresAt = parsed.toISOString();
        } else if (expiry !== "none") {
          expiresAt = new Date(now.getTime() + Number(expiry) * 86400000).toISOString();
        }
        mutate((diagram, state, owner) => {
          if (!diagram.versions.length) throw new Error("请先保存至少一个版本。");
          const fixed = values.get("mode") === "fixed";
          const ver = fixed
            ? diagram.versions.find((v) => v.number === Number(values.get("version")))
            : null;
          if (fixed && !ver) throw new Error("所选版本已不可用。");
          diagram.links.unshift({
            id: newId(),
            createdAt: now.toISOString(),
            expiresAt,
            revokedAt: null,
            visits: 0,
            version: ver?.number ?? null,
            snapshot: ver ? structuredClone(ver.content) : null,
          });
          logAction(state, owner.id, "创建分享链接", diagram.title);
        }, "已生成只读分享链接");
      }

      if (form.dataset.shForm === "add-member") {
        mutate((diagram, state, owner) => {
          const user = state.accounts.find((u) => u.id === values.get("member"));
          if (!user?.active || user.id === owner.id || !user.roles.includes("User") || user.roles.includes("Admin")) {
            throw new Error("所选账号无法添加为协作者。");
          }
          if (diagram.collaborators.some((c) => c.accountId === user.id)) {
            throw new Error("该账号已在协作者列表中。");
          }
          const access = values.get("access") === "edit" ? "edit" : "view";
          diagram.collaborators.push({ accountId: user.id, access });
          logAction(state, owner.id, "添加协作者", `${diagram.title} · ${user.name}`);
        }, "已添加协作者");
      }

      if (form.dataset.shForm === "transfer") {
        const recipientId = String(values.get("recipient") ?? "");
        const recipient = readState().accounts.find((u) => u.id === recipientId);
        if (!recipient) throw new Error("请选择接收账号。");
        openModal({
          title: "确认转交所有权",
          body: `<div class="callout callout--danger">${icon("warn", 16)}<span>确定将「${html(opened.title)}」永久转交给 <strong>${html(recipient.name)}</strong>？你将降级为可编辑协作者，且旧分享链接立即失效。</span></div>`,
          submitLabel: "确认转交",
          danger: true,
          onSubmit() {
            mutate(
              (diagram, state, owner) => {
                const nextOwner = state.accounts.find((u) => u.id === recipientId);
                if (!nextOwner?.active || !nextOwner.roles.includes("User") || nextOwner.id === owner.id) {
                  throw new Error("接收账号不可用。");
                }
                diagram.ownerId = nextOwner.id;
                diagram.folderId = null;
                diagram.collaborators = diagram.collaborators.filter(
                  (m) => m.accountId !== nextOwner.id && m.accountId !== owner.id,
                );
                diagram.collaborators.push({ accountId: owner.id, access: "edit" });
                revokeLinks(diagram);
                logAction(state, owner.id, "转交所有权", `${diagram.title} → ${nextOwner.name}`);
              },
              "所有权已转交",
              "diagram.transfer",
            );
            dialog.close();
            toast(`已将所有权转交给 ${recipient.name}`);
          },
        });
        return;
      }

      manualCopy = "";
      renderShare();
    } catch (e) {
      errMsg = e.message;
      renderShare();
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
      manualCopy = "";
      notice = "";
      errMsg = "";
      renderShare();
      return;
    }
    const btn = event.target.closest("[data-sh-action]");
    if (!btn) return;
    const cmd = btn.dataset.shAction;

    if (cmd === "copy-link") {
      const url = shareUrl(btn.dataset.linkId);
      try {
        await navigator.clipboard.writeText(url);
        notice = "链接已复制到剪贴板";
        errMsg = "";
        manualCopy = "";
      } catch {
        manualCopy = url;
        notice = "";
      }
      renderShare();
    }

    if (cmd === "revoke") {
      openModal({
        title: "撤销分享链接",
        body: `<div class="callout callout--warn">${icon("warn", 16)}<span>撤销后该链接立即永久失效，无法恢复。其他有效链接不受影响。</span></div>`,
        submitLabel: "确认撤销",
        danger: true,
        onSubmit() {
          mutate((diagram, state, owner) => {
            const link = diagram.links.find((l) => l.id === btn.dataset.linkId);
            if (!link || linkStatus(link) !== "active") throw new Error("该链接已失效。");
            link.revokedAt = new Date().toISOString();
            link.snapshot = null;
            logAction(state, owner.id, "撤销分享链接", diagram.title);
          }, "分享链接已撤销");
          renderShare();
        },
      });
    }

    if (cmd === "remove-member") {
      openModal({
        title: "移除协作者",
        body: `<div class="callout callout--warn">${icon("warn", 16)}<span>移除后该用户将立即无法访问此流程图。</span></div>`,
        submitLabel: "确认移除",
        danger: true,
        onSubmit() {
          mutate((diagram, state, owner) => {
            diagram.collaborators = diagram.collaborators.filter(
              (c) => c.accountId !== btn.dataset.memberId,
            );
            logAction(state, owner.id, "移除协作者", diagram.title);
          }, "已移除协作者");
          renderShare();
        },
      });
    }
  });

  document.body.append(dialog);
  if (renderShare()) dialog.showModal();
}
