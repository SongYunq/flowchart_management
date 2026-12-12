import {
  contentBytes, diagramContent, getAccess, hasPermission, logAction,
  newId, readState, revokeLinks, updateState,
} from './store.js';

const kinds = {
  start: '开始', process: '处理步骤', decision: '条件判断', end: '结束', io: '输入或输出',
};

const themes = {
  indigo: ['#eeedff', '#aea4fa', '#4236a2'],
  teal: ['#e4f8f2', '#91cebf', '#1b6c59'],
  amber: ['#fef2db', '#e6bc71', '#815a1c'],
  rose: ['#fdeaf0', '#eab0c4', '#9a385a'],
  blue: ['#e7f2ff', '#a1c5ee', '#315c9e'],
  violet: ['#f3eaff', '#cfb5f0', '#69439c'],
};

const icons = {
  back: '<path d="M19 12H5m7-7-7 7 7 7"/>',
  brand: '<rect x="8" y="2.5" width="8" height="5.5" rx="1.3"/><rect x="2" y="16" width="8" height="5.5" rx="1.3"/><rect x="14" y="16" width="8" height="5.5" rx="1.3"/><path d="M12 8v4m-6 4v-4h12v4"/>',
  clock: '<circle cx="12" cy="12" r="8.5"/><path d="M12 7.5V12l3 2"/>',
  link: '<path d="M10 13.5l4-4M8.5 15l-1 1a3.4 3.4 0 0 1-4.8-4.8l4-4a3.4 3.4 0 0 1 4.8 0M15.5 9l1-1a3.4 3.4 0 0 1 4.8 4.8l-4 4a3.4 3.4 0 0 1-4.8 0"/>',
  save: '<path d="M5 4h12l3 3v13H4V4h1Z"/><path d="M8 4v6h8V4M8 20v-6h8v6"/>',
  download: '<path d="M12 3v12m-4-4 4 4 4-4M5 15v5h14v-5"/>',
  copy: '<rect x="8" y="8" width="12" height="12" rx="2"/><path d="M16 8V5a1 1 0 0 0-1-1H5a1 1 0 0 0-1 1v10a1 1 0 0 0 1 1h3"/>',
  close: '<path d="m6 6 12 12M18 6 6 18"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  minus: '<path d="M5 12h14"/>',
  grid: '<rect x="4" y="4" width="16" height="16" rx="2"/><path d="M4 12h16M12 4v16"/>',
  eye: '<path d="M2.5 12s3.5-6 9.5-6 9.5 6 9.5 6-3.5 6-9.5 6-9.5-6-9.5-6Z"/><circle cx="12" cy="12" r="2.5"/>',
  trash: '<path d="M4 7h16M9 7V4h6v3m3 0-1 13H7L6 7m4 4v5m4-5v5"/>',
};

function icon(name) {
  return `<svg class="ed-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${icons[name]}</svg>`;
}

function esc(value) {
  return String(value ?? '').replace(/[&<>"']/g, char => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
  })[char]);
}

function attr(value) {
  return esc(value);
}

function date(value) {
  return new Intl.DateTimeFormat('zh-CN', {
    month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
  }).format(new Date(value));
}

function action(id, label, { image, primary, danger, iconOnly, data = '' } = {}) {
  const className = ['ed-btn', primary && 'ed-btn-primary', danger && 'ed-btn-danger', iconOnly && 'ed-icon-btn']
    .filter(Boolean).join(' ');
  return `<button type="button" class="${className}" data-ed-action="${id}" ${data}${iconOnly ? ` aria-label="${label}" title="${label}"` : ''}>${image ? icon(image) : ''}${iconOnly ? '' : label}</button>`;
}

function formError(dialog, message) {
  dialog.querySelector('.ed-alert').textContent = message;
}

function dialogShell(title, { subtitle = '', wide = false } = {}) {
  const dialog = document.createElement('dialog');
  dialog.className = wide ? 'ed-dialog ed-dialog-wide' : 'ed-dialog';
  const headingId = `ed-heading-${newId()}`;
  dialog.setAttribute('aria-labelledby', headingId);
  const head = () => `<header class="ed-dialog-head"><div><h2 id="${headingId}">${esc(title)}</h2>${subtitle ? `<p>${esc(subtitle)}</p>` : ''}</div>${action('close', '关闭', {image: 'close', iconOnly: true})}</header>`;
  const onNavigate = () => dialog.close();
  window.addEventListener('hashchange', onNavigate);
  dialog.addEventListener('close', () => {
    window.removeEventListener('hashchange', onNavigate);
    dialog.remove();
  }, {once: true});
  dialog.addEventListener('click', event => {
    if (event.target === dialog || event.target.closest('[data-ed-action="close"]')) dialog.close();
  });
  document.body.append(dialog);
  return {dialog, head};
}

function confirmation(title, description, label, {danger = false, alternate, onAlternate, onConfirm}) {
  const {dialog, head} = dialogShell(title);
  dialog.innerHTML = `${head()}<div class="ed-dialog-body">
    <p class="ed-help">${esc(description)}</p><p class="ed-alert" role="alert"></p>
    <div class="ed-dialog-foot">${action(alternate ? 'alternate' : 'close', alternate || '取消')}${action('confirm', label, {primary: !danger, danger})}</div>
  </div>`;
  dialog.addEventListener('click', event => {
    const command = event.target.closest('[data-ed-action]')?.dataset.edAction;
    if (command === 'alternate') {
      dialog.close();
      onAlternate();
    }
    if (command === 'confirm') {
      try {
        onConfirm();
        dialog.close();
      } catch (error) {
        formError(dialog, error.message);
      }
    }
  });
  dialog.showModal();
}

function empty(title, description, button = '') {
  return `<div class="ed-empty"><span class="ed-brand">${icon('brand')}</span><h2>${esc(title)}</h2><p>${esc(description)}</p>${button}</div>`;
}

function position(node) {
  return {x: 80 + 5.6 * Number(node.x), y: 46 + 3.68 * Number(node.y)};
}

function nodeSize(kind) {
  if (kind === 'decision') return {w: 112, h: 64};
  if (kind === 'start' || kind === 'end') return {w: 96, h: 39};
  return {w: 108, h: 43};
}

function drawNode(node, theme, {interactive, selected, labels}) {
  const {x, y} = position(node);
  const {w, h} = nodeSize(node.kind);
  const [fill, stroke, color] = node.kind === 'decision' ? themes.amber
    : node.kind === 'start' || node.kind === 'end' ? themes.teal : (themes[theme] || themes.indigo);
  const shape = node.kind === 'decision'
    ? `<polygon points="0,-${h / 2} ${w / 2},0 0,${h / 2} -${w / 2},0"/>`
    : node.kind === 'io' ? `<polygon points="${-w / 2 + 12},-${h / 2} ${w / 2},-${h / 2} ${w / 2 - 12},${h / 2} -${w / 2},${h / 2}"/>`
      : `<rect x="${-w / 2}" y="${-h / 2}" width="${w}" height="${h}" rx="${node.kind === 'process' ? 7 : 19}"/>`;
  const characters = Array.from(node.label || kinds[node.kind] || '步骤');
  const limit = node.kind === 'decision' ? 5 : 6;
  const label = characters.length > limit ? `${characters.slice(0, limit).join('')}…` : characters.join('');
  const marked = selected === node.id;
  return `<g class="ed-graph-node" transform="translate(${x} ${y})"${interactive ? ` data-node-id="${attr(node.id)}" tabindex="0" role="button" aria-label="${attr(node.label || kinds[node.kind])}" aria-pressed="${marked}"` : ''}>
    <title>${esc(node.label || kinds[node.kind])}</title>
    <g fill="${fill}" stroke="${marked ? '#5147dd' : stroke}" stroke-width="${marked ? 3 : 1.65}">${shape}</g>
    ${labels ? `<text x="0" y="0" dominant-baseline="central" text-anchor="middle" fill="${color}" font-size="14" font-weight="600">${esc(label)}</text>` : `<path d="M-17 0h34" stroke="${stroke}" stroke-width="3" stroke-linecap="round"/>`}
  </g>`;
}

function drawEdge(from, to, label, labels) {
  const origin = position(from);
  const end = position(to);
  const dx = end.x - origin.x;
  const dy = end.y - origin.y;
  const distance = Math.hypot(dx, dy);
  if (!distance) return '';
  const ux = dx / distance;
  const uy = dy / distance;
  function boundary(node) {
    const {w, h} = nodeSize(node.kind);
    if (node.kind === 'decision') return 1 / (Math.abs(ux) / (w / 2) + Math.abs(uy) / (h / 2));
    return Math.min(w / 2 / Math.abs(ux), h / 2 / Math.abs(uy));
  }
  const a = boundary(from) + 2;
  const b = boundary(to) + 2;
  if (a + b >= distance) return '';
  const sx = origin.x + ux * a;
  const sy = origin.y + uy * a;
  const tx = end.x - ux * b;
  const ty = end.y - uy * b;
  const ax = tx - ux * 7;
  const ay = ty - uy * 7;
  return `<g fill="none" stroke="#929bb7" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
      <path d="M${sx} ${sy}L${tx} ${ty}M${ax - uy * 4} ${ay + ux * 4}L${tx} ${ty}L${ax + uy * 4} ${ay - ux * 4}"/>
    </g>${label && labels ? `<text x="${(sx + tx) / 2 - uy * 10}" y="${(sy + ty) / 2 - ux * 9}" fill="#697083" font-size="12" text-anchor="middle">${esc(label)}</text>` : ''}`;
}

export function renderDiagramPreview(content, theme, options = {}) {
  const { interactive = false, selected, labels = true, compact = false, accessible = false } = options;
  const nodes = content?.nodes || [];
  const map = new Map(nodes.map(node => [node.id, node]));
  const edges = (content?.edges || []).map(edge => {
    const from = map.get(edge.from);
    const to = map.get(edge.to);
    return from && to ? drawEdge(from, to, edge.label, labels) : '';
  }).join('');
  let viewBox = '0 0 720 460';
  if (compact && nodes.length) {
    const points = nodes.map(position);
    const left = Math.min(...points.map(p => p.x)) - 82;
    const right = Math.max(...points.map(p => p.x)) + 82;
    const top = Math.min(...points.map(p => p.y)) - 45;
    const bottom = Math.max(...points.map(p => p.y)) + 45;
    viewBox = `${left} ${top} ${right - left} ${bottom - top}`;
  }
  const accessibility = interactive ? 'role="group" aria-label="流程图画布"'
    : accessible ? `role="img" aria-label="${attr(`流程图：${nodes.map(node => node.label).join('、')}`)}"`
      : 'aria-hidden="true"';
  return `<svg xmlns="http://www.w3.org/2000/svg" class="ed-graph" viewBox="${viewBox}" ${accessibility} font-family="system-ui, sans-serif">
      ${edges}${nodes.map(node => drawNode(node, theme, {interactive, selected, labels})).join('')}
    </svg>`;
}

function chartMarkup(content, theme, options) {
  if (typeof content?.xml === 'string') {
    return empty('已导入源文件', '此原型保留原文件，图形预览将在接入绘图工具后可用。');
  }
  if (!content?.nodes?.length) {
    return options.interactive
      ? empty('从第一个节点开始', '从左侧添加节点，试一试流程图的编辑和保存。', action('sample', '插入示例流程', {image: 'plus'}))
      : empty('这张图还是空白的', '这张图的当前版本没有图形内容。');
  }
  return renderDiagramPreview(content, theme, options);
}

function permittedDiagram(state, diagramId, accountId, permission) {
  const account = state.accounts.find(candidate => candidate.id === accountId);
  const diagram = state.diagrams.find(candidate => candidate.id === diagramId);
  const access = getAccess(diagram, account);
  if (!access) throw new Error('流程图已不可用或访问权限已变更。');
  const required = permission === 'edit' ? (access === 'owner' ? 'diagram.edit_own' : 'diagram.edit_shared') : permission;
  const ownerOnly = permission !== 'edit' && permission !== 'diagram.create';
  if ((ownerOnly ? access !== 'owner' : access === 'view') || !hasPermission(state, account, required)) {
    throw new Error('你当前没有权限执行此操作。');
  }
  return {diagram, account};
}

function withDiagram(diagramId, accountId, permission, callback) {
  return updateState(state => {
    const allowed = permittedDiagram(state, diagramId, accountId, permission);
    return callback(allowed.diagram, state, allowed.account);
  });
}

function appendVersion(diagram, state, account, content, operation) {
  const now = new Date().toISOString();
  const number = (diagram.versions[0]?.number || 0) + 1;
  diagram.versions.unshift({number, createdAt: now, authorId: account.id, content: structuredClone(content)});
  diagram.versions = diagram.versions.slice(0, 20);
  diagram.updatedAt = now;
  diagram.bytes = contentBytes(content);
  logAction(state, account.id, operation, diagram.title);
  return {diagram, number};
}

function openExportDialog(diagram, content) {
  const {dialog, head} = dialogShell('导出流程图', {subtitle: diagram.title});
  const imported = typeof content.xml === 'string';
  dialog.innerHTML = `${head()}<div class="ed-dialog-body">
    <p class="ed-help">${imported ? '源文件可按导入时的格式原样下载。' : '导出当前已保存的内容。'}</p>
    <div class="ed-action-row">
      ${action('png', 'PNG 图片', {image: 'download', data: imported ? 'disabled' : ''})}
      ${action('svg', 'SVG 图片', {image: 'download', data: imported ? 'disabled' : ''})}
      ${action('drawio', '.drawio 文件', {image: 'download'})}
    </div><p class="ed-alert" role="alert"></p>
  </div>`;
  dialog.addEventListener('click', async event => {
    const type = event.target.closest('[data-ed-action]')?.dataset.edAction;
    if (!['png', 'svg', 'drawio'].includes(type)) return;
    try {
      await exportDiagram(diagram, content, type);
      dialog.close();
    } catch {
      formError(dialog, '暂时无法导出，请重试。');
    }
  });
  dialog.showModal();
}

function drawioFile(content) {
  const nodes = (content.nodes || []).map(node => {
    const {x, y} = position(node);
    const {w, h} = nodeSize(node.kind);
    const style = {start: 'rounded=1;arcSize=50;', end: 'rounded=1;arcSize=50;', decision: 'rhombus;', io: 'shape=parallelogram;'}[node.kind] || 'rounded=1;';
    return `<mxCell id="n-${attr(node.id)}" value="${attr(node.label)}" style="${style}whiteSpace=wrap;html=0;" vertex="1" parent="1"><mxGeometry x="${x - w / 2}" y="${y - h / 2}" width="${w}" height="${h}" as="geometry"/></mxCell>`;
  }).join('');
  const edges = (content.edges || []).map((edge, index) => `<mxCell id="e-${index}" value="${attr(edge.label)}" style="endArrow=classic;html=0;" edge="1" parent="1" source="n-${attr(edge.from)}" target="n-${attr(edge.to)}"><mxGeometry relative="1" as="geometry"/></mxCell>`).join('');
  return `<mxfile><diagram name="第 1 页"><mxGraphModel grid="${content.grid ? 1 : 0}"><root><mxCell id="0"/><mxCell id="1" parent="0"/>${nodes}${edges}</root></mxGraphModel></diagram></mxfile>`;
}

async function exportDiagram(diagram, content, type) {
  let blob;
  if (type === 'drawio') {
    blob = new Blob([content.xml ?? drawioFile(content)], {type: 'application/xml;charset=utf-8'});
  } else {
    const svg = renderDiagramPreview(content, diagram.theme).replace('<svg ', '<svg width="720" height="460" ');
    blob = new Blob([svg], {type: 'image/svg+xml;charset=utf-8'});
    if (type === 'png') {
      const svgUrl = URL.createObjectURL(blob);
      try {
        const image = new Image();
        image.src = svgUrl;
        await image.decode();
        const canvas = document.createElement('canvas');
        canvas.width = 1440;
        canvas.height = 920;
        const context = canvas.getContext('2d');
        context.fillStyle = '#fff';
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.drawImage(image, 0, 0, canvas.width, canvas.height);
        blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/png'));
      } finally {
        URL.revokeObjectURL(svgUrl);
      }
      if (!blob) throw new Error('无法创建图片');
    }
  }
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = `${diagram.title}.${type}`;
  document.body.append(anchor);
  anchor.click();
  anchor.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 1000);
}

export function mountEditor(root, ctx) {
  const {account, mode, navigate, toast} = ctx;
  let diagram = ctx.diagram;
  let draft = structuredClone(ctx.content ?? (diagram ? diagramContent(diagram) : {nodes: [], edges: [], grid: true}));
  let basedOn = diagram?.versions[0]?.number || 0;
  let dirty = false;
  let history = false;
  let selectedVersion = null;
  let selectedNode = null;
  let zoom = 100;
  let drag = null;
  const state = readState();
  const canCreate = mode === 'edit' && hasPermission(state, account, 'diagram.create');
  const canShare = mode === 'edit' && getAccess(diagram, account) === 'owner'
    && (hasPermission(state, account, 'diagram.share') || hasPermission(state, account, 'diagram.transfer'));

  function render() {
    const readonly = mode !== 'edit';
    const selected = draft.nodes.find(node => node.id === selectedNode);
    const display = selectedVersion?.content || draft;
    const viewingDraft = !readonly && !selectedVersion;
    const forms = viewingDraft && typeof draft.xml !== 'string';
    const safeZoom = Math.max(60, Math.min(150, zoom));
    const title = diagram?.title || '链接不可用';
    const details = readonly ? (diagram ? (ctx.readonlyLabel || '只读预览') : '分享预览')
      : dirty ? '有未保存的修改' : basedOn ? `已保存 · 版本 ${basedOn}` : '尚未保存';
    const headLeft = mode === 'guest'
      ? `<span class="ed-brand">${icon('brand')}</span>`
      : action('back', '返回工作台', {image: 'back'});
    const headRight = readonly
      ? `<span class="ed-badge">${icon('eye')} 只读</span>`
      : action('history', '历史版本', {image: 'clock'}) + (canCreate ? action('copy', '另存为副本', {image: 'copy'}) : '') +
        action('export', '导出', {image: 'download'}) + (canShare ? action('share', '分享', {image: 'link'}) : '') +
        action('save', '保存', {image: 'save', primary: true, data: selectedVersion ? 'disabled' : ''});

    root.innerHTML = `<section class="ed-page ${readonly ? 'ed-viewer' : ''}">
      <header class="ed-header">
        ${headLeft}<span class="ed-divider"></span>
        <div class="ed-header-title"><h1>${esc(title)}</h1><p role="status">${esc(details)}</p></div>
        <div class="ed-header-actions">${headRight}</div>
      </header>
      ${selectedVersion ? `<div class="ed-banner">正在预览第 ${selectedVersion.number} 版 ${action('return-current', '返回当前图')}</div>` : ''}
      <div class="${readonly ? 'ed-viewer-main' : 'ed-main'}">
        ${readonly ? '' : `<aside class="ed-inspector">
          <section class="ed-panel-section"><h2 class="ed-panel-heading">绘图原型</h2>
            <p class="ed-help">选择一种图形添加节点，拖动节点调整位置。</p>
            <div class="ed-shapes">${Object.entries(kinds).map(([kind, label]) => action('add', `<span class="ed-shape-icon" data-type="${kind === 'start' || kind === 'end' ? 'terminal' : kind}"></span>${label}`, {data: `data-kind="${kind}" ${forms ? '' : 'disabled'}`})).join('')}</div>
          </section>
          <section class="ed-panel-section"><h2 class="ed-panel-heading">节点属性</h2>
            ${selected && forms ? `<label class="ed-field">节点文字<input name="node-label" type="text" maxlength="40" value="${attr(selected.label)}"></label>
              <label class="ed-field">图形<select name="node-kind">${Object.entries(kinds).map(([key, label]) => `<option value="${key}" ${key === selected.kind ? 'selected' : ''}>${label}</option>`).join('')}</select></label>
              ${action('remove', '移除节点', {image: 'trash', danger: true})}` : '<p class="ed-help">选择画布中的节点查看属性。</p>'}
          </section>
        </aside>`}
        <div class="ed-stage" data-grid="${Boolean(display.grid)}">
          <div class="ed-sheet">
            <div class="ed-graph-viewport" style="--ed-zoom:${safeZoom / 100}">
              ${diagram ? chartMarkup(display, diagram.theme, {interactive: forms, selected: selectedNode, accessible: true}) : empty(title, ctx.readonlyLabel || '请联系分享者获取有效链接。')}
            </div>
          </div>
          ${diagram ? `<div class="ed-stage-tools" aria-label="画布工具">
            ${action('zoom-out', '缩小', {image: 'minus', iconOnly: true})}<span class="ed-percent">${safeZoom}%</span>
            ${action('zoom-in', '放大', {image: 'plus', iconOnly: true})}
            ${viewingDraft ? `<button type="button" class="ed-btn ed-grid-toggle" data-ed-action="grid" aria-pressed="${Boolean(draft.grid)}">${icon('grid')} 网格</button>` : ''}
          </div>` : ''}
        </div>
        ${history && !readonly ? renderHistory() : ''}
      </div>
    </section>`;
  }

  function renderHistory() {
    const accounts = readState().accounts;
    return `<aside class="ed-history">
      <div class="ed-history-head"><h2 class="ed-panel-heading">历史版本</h2>${action('history', '关闭历史版本', {image: 'close', iconOnly: true})}</div>
      <p class="ed-help">每次保存生成一版，保留最近 20 版。</p>
      <div class="ed-versions">
        ${diagram.versions.length ? diagram.versions.map((version, index) => {
          const author = accounts.find(item => item.id === version.authorId);
          return `<button type="button" class="ed-version" data-ed-action="version" data-number="${version.number}" aria-pressed="${selectedVersion?.number === version.number}">
            <b>第 ${version.number} 版 ${index === 0 ? '<span class="ed-badge ok">当前</span>' : ''}</b>
            <small>${date(version.createdAt)} · ${esc(author?.name || '原账号')}</small></button>`;
        }).join('') : '<p class="ed-help">还没有保存记录。</p>'}
      </div>
      ${selectedVersion && selectedVersion.number !== diagram.versions[0]?.number ? action('restore', '回滚到这个版本', {primary: true}) : ''}
    </aside>`;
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
    const result = withDiagram(diagram.id, account.id, 'edit', (latest, model, actor) => {
      const currentNumber = latest.versions[0]?.number || 0;
      if (expected !== currentNumber) return {conflict: true, diagram: latest, number: currentNumber};
      return appendVersion(latest, model, actor, draft, '保存流程图');
    });
    if (result.conflict) {
      confirmation('保存冲突', `当前已保存的是第 ${result.number} 版。你可以放弃本次修改并查看已保存内容，或确认覆盖并生成一个新版本。`, '覆盖并保存', {
        alternate: '放弃本次修改',
        onAlternate: () => adopt(result),
        onConfirm: () => save(result.number),
      });
      return;
    }
    adopt(result);
    toast(`已保存为第 ${result.number} 版`);
  }

  function add(kind) {
    const from = draft.nodes.find(node => node.id === selectedNode) || draft.nodes.at(-1);
    let x = from?.x ?? 50;
    let y = from ? from.y + 19 : 13;
    if (y > 97) {
      x = x > 65 ? 25 : x + 24;
      y = 13;
    }
    const node = {id: newId(), label: kinds[kind], kind, x, y};
    if (from) draft.edges.push({from: from.id, to: node.id});
    draft.nodes.push(node);
    selectedNode = node.id;
    dirty = true;
    render();
    root.querySelector('[name="node-label"]')?.focus();
  }

  function sample() {
    const nodes = [
      {id: newId(), label: '开始', kind: 'start', x: 50, y: 8},
      {id: newId(), label: '提交申请', kind: 'process', x: 50, y: 29},
      {id: newId(), label: '资料完整？', kind: 'decision', x: 50, y: 53},
      {id: newId(), label: '补充材料', kind: 'process', x: 80, y: 53},
      {id: newId(), label: '登记完成', kind: 'end', x: 50, y: 79},
    ];
    draft.nodes = nodes;
    draft.edges = [
      {from: nodes[0].id, to: nodes[1].id},
      {from: nodes[1].id, to: nodes[2].id},
      {from: nodes[2].id, to: nodes[3].id, label: '否'},
      {from: nodes[2].id, to: nodes[4].id, label: '是'},
    ];
    dirty = true;
    render();
  }

  function copy() {
    confirmation('另存为副本', '副本使用当前已保存的内容，归你所有并保存在根目录。', '创建副本', {
      onConfirm: () => {
        const created = withDiagram(diagram.id, account.id, 'diagram.create', (latest, model, actor) => {
          const content = structuredClone(diagramContent(latest));
          const now = new Date().toISOString();
          const result = {
            id: newId(), title: `${latest.title} - 副本`, ownerId: actor.id, creatorId: actor.id,
            folderId: null, createdAt: now, updatedAt: now, deletedAt: null, theme: latest.theme,
            bytes: contentBytes(content), grid: content.grid, collaborators: [], links: [],
            versions: latest.versions.length ? [{number: 1, createdAt: now, authorId: actor.id, content}] : [],
          };
          model.diagrams.push(result);
          logAction(model, actor.id, '复制流程图', result.title);
          return result;
        });
        navigate(`editor/${created.id}`);
        toast('副本已创建');
      },
    });
  }

  function onClick(event) {
    const node = event.target.closest('[data-node-id]');
    if (node && mode === 'edit' && node.dataset.nodeId !== selectedNode) {
      selectedNode = node.dataset.nodeId;
      render();
      return;
    }
    const button = event.target.closest('[data-ed-action]');
    if (!button) return;
    const command = button.dataset.edAction;
    try {
      if (command === 'back') {
        if (dirty) {
          confirmation('离开编辑器？', '未保存的修改会丢失。', '放弃修改并离开', {
            danger: true, onConfirm: () => navigate('mine'),
          });
        } else navigate('mine');
      }
      if (command === 'zoom-out' || command === 'zoom-in') {
        zoom = Math.max(60, Math.min(150, zoom + (command === 'zoom-in' ? 10 : -10)));
        render();
      }
      if (mode !== 'edit') return;
      if (command === 'history') {
        history = !history;
        selectedVersion = null;
        if (history) {
          const latest = permittedDiagram(readState(), diagram.id, account.id, 'edit');
          diagram = latest.diagram;
        }
        render();
      }
      if (command === 'version') {
        selectedVersion = diagram.versions.find(version => version.number === Number(button.dataset.number));
        render();
      }
      if (command === 'return-current') {
        selectedVersion = null;
        render();
      }
      if (command === 'restore' && selectedVersion) {
        const target = selectedVersion.number;
        confirmation('回滚历史版本', `将第 ${target} 版的内容保存为一个新版本。历史版本按最近 20 版保留。${dirty ? '未保存的修改会丢失。' : ''}`, '确认回滚', {
          onConfirm: () => {
            const result = withDiagram(diagram.id, account.id, 'edit', (latest, model, actor) => {
              const version = latest.versions.find(item => item.number === target);
              if (!version) throw new Error('该版本已不在历史记录中。');
              return appendVersion(latest, model, actor, version.content, '回滚流程图');
            });
            adopt(result);
            toast(`已回滚并生成第 ${result.number} 版`);
          },
        });
      }
      if (command === 'grid') {
        draft.grid = !draft.grid;
        dirty = true;
        render();
      }
      if (command === 'sample') sample();
      if (command === 'add' && kinds[button.dataset.kind]) add(button.dataset.kind);
      if (command === 'remove') {
        draft.nodes = draft.nodes.filter(item => item.id !== selectedNode);
        draft.edges = draft.edges.filter(edge => edge.from !== selectedNode && edge.to !== selectedNode);
        selectedNode = null;
        dirty = true;
        render();
      }
      if (command === 'save') save();
      if (command === 'share' && canShare) openShareDialog(diagram.id, {...ctx, render: () => {
        const state = readState();
        const latest = state.diagrams.find(item => item.id === diagram.id);
        const current = state.accounts.find(item => item.id === account.id);
        if (getAccess(latest, current) !== 'owner') navigate('mine');
      }});
      if (command === 'copy') copy();
      if (command === 'export') {
        if (!basedOn) toast('请先保存流程图');
        else {
          const {diagram: latest} = permittedDiagram(readState(), diagram.id, account.id, 'edit');
          openExportDialog(latest, diagramContent(latest));
        }
      }
    } catch (error) {
      toast(error.message);
    }
  }

  function onInput(event) {
    const node = draft.nodes.find(item => item.id === selectedNode);
    if (mode !== 'edit' || selectedVersion || !node) return;
    if (event.target.name === 'node-label') node.label = event.target.value;
    else if (event.target.name === 'node-kind') node.kind = event.target.value;
    else return;
    dirty = true;
    root.querySelector('.ed-header-title p').textContent = '有未保存的修改';
    root.querySelector('.ed-graph-viewport').innerHTML = renderDiagramPreview(draft, diagram.theme, {interactive: true, selected: selectedNode});
  }

  function onKey(event) {
    const node = event.target.closest('[data-node-id]');
    if (node && [' ', 'Enter'].includes(event.key)) {
      event.preventDefault();
      selectedNode = node.dataset.nodeId;
      render();
      root.querySelector('[name="node-label"]')?.focus();
    }
    if (mode === 'edit' && !selectedVersion && (event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 's') {
      event.preventDefault();
      try { save(); } catch (error) { toast(error.message); }
    }
  }

  function onPointerDown(event) {
    const target = event.target.closest('[data-node-id]');
    if (!target || event.button !== 0) return;
    const node = draft.nodes.find(item => item.id === target.dataset.nodeId);
    const graph = target.ownerSVGElement;
    const inverse = graph.getScreenCTM()?.inverse();
    if (!node || !inverse) return;
    drag = {target, node, inverse, x: event.clientX, y: event.clientY, pointer: event.pointerId, moved: false};
  }

  function onPointerMove(event) {
    if (!drag || drag.pointer !== event.pointerId || !(event.buttons & 1)) return;
    if (!drag.moved && Math.hypot(event.clientX - drag.x, event.clientY - drag.y) < 4) return;
    drag.moved = true;
    const start = new DOMPoint(drag.x, drag.y).matrixTransform(drag.inverse);
    const point = new DOMPoint(event.clientX, event.clientY).matrixTransform(drag.inverse);
    drag.dx = (point.x - start.x) / 5.6;
    drag.dy = (point.y - start.y) / 3.68;
    const positionAfter = position({x: drag.node.x + drag.dx, y: drag.node.y + drag.dy});
    drag.target.setAttribute('transform', `translate(${positionAfter.x} ${positionAfter.y})`);
  }

  function onPointerUp(event) {
    if (!drag || drag.pointer !== event.pointerId) return;
    if (drag.moved && event.type !== 'pointercancel') {
      drag.node.x = Math.max(0, Math.min(100, drag.node.x + drag.dx));
      drag.node.y = Math.max(0, Math.min(100, drag.node.y + drag.dy));
      dirty = true;
      selectedNode = drag.node.id;
      render();
    } else if (drag.moved) render();
    drag = null;
  }

  // Bind to the mounted page, since application navigation replaces this element.
  render();
  root.onclick = onClick;
  root.oninput = onInput;
  root.onkeydown = onKey;
  root.onpointerdown = onPointerDown;
  root.onpointermove = onPointerMove;
  root.onpointerup = onPointerUp;
  root.onpointercancel = onPointerUp;
  return () => {
    root.onclick = root.oninput = root.onkeydown = root.onpointerdown = null;
    root.onpointermove = root.onpointerup = root.onpointercancel = null;
  };
}

function shareUrl(id) {
  return `${location.href.split('#')[0]}#/shared/${encodeURIComponent(id)}`;
}

function shareStatus(link) {
  if (link.revokedAt) return '已撤销';
  if (link.expiresAt && Date.parse(link.expiresAt) <= Date.now()) return '已过期';
  return '有效';
}

export function openShareDialog(diagramId, ctx) {
  const {account, toast} = ctx;
  const snapshot = readState();
  const actor = snapshot.accounts.find(item => item.id === account.id);
  const opened = snapshot.diagrams.find(item => item.id === diagramId);
  const canShare = hasPermission(snapshot, actor, 'diagram.share');
  const canTransfer = hasPermission(snapshot, actor, 'diagram.transfer');
  if (getAccess(opened, actor) !== 'owner' || (!canShare && !canTransfer)) {
    toast('你当前没有权限管理这张图的分享。');
    return;
  }

  const {dialog, head} = dialogShell('分享与授权', {subtitle: opened.title, wide: true});
  let section = canShare ? 'links' : 'people';
  let manualCopy = '';
  let notice = '';

  function renderShare() {
    const state = readState();
    const diagram = state.diagrams.find(item => item.id === diagramId);
    const current = state.accounts.find(item => item.id === account.id);
    if (getAccess(diagram, current) !== 'owner') {
      dialog.close();
      ctx.render?.();
      return false;
    }
    dialog.innerHTML = `${head()}<nav class="ed-tabs" aria-label="分享设置">
      ${canShare ? `<button type="button" class="ed-tab" data-ed-action="links" aria-pressed="${section === 'links'}">分享链接</button>` : ''}
      <button type="button" class="ed-tab" data-ed-action="people" aria-pressed="${section === 'people'}">协作者${canShare ? ` (${diagram.collaborators.length})` : ''}</button>
    </nav><div class="ed-dialog-body">
      ${section === 'links' ? renderLinks(diagram) : renderPeople(diagram, state)}
      <p class="ed-notice" role="status">${esc(notice)}</p>
      <p class="ed-alert" role="alert"></p>
    </div>`;
    return true;
  }

  function renderLinks(diagram) {
    const rows = diagram.links.map(link => {
      const status = shareStatus(link);
      const mode = link.version === null ? '查看最新版' : `固定第 ${link.version} 版`;
      const dataset = `data-link-id="${attr(link.id)}"`;
      return `<li class="ed-dialog-item"><div>
        <strong>${mode} <span class="ed-badge ${status === '有效' ? 'ok' : 'off'}">${status}</span></strong>
        <p>${link.expiresAt ? `${date(link.expiresAt)} 到期` : '永久有效'} · 访问 ${link.visits} 次</p>
      </div>${status !== '有效' ? '' : `<div class="ed-action-row">
        <a class="ed-btn" href="${attr(shareUrl(link.id))}" target="_blank" rel="noopener" aria-label="打开${mode}链接">打开</a>
        ${action('copy-link', '复制链接', {data: dataset})}
        ${action('revoke', '撤销', {data: dataset, danger: true})}
      </div>`}</li>`;
    }).join('');

    return `<form class="ed-share-form" data-ed-form="create-link">
      <h3>创建只读链接</h3>
      ${diagram.versions.length ? `<p class="ed-help">演示链接可在当前浏览器的新标签页中打开，仅供查看。</p>
      <div class="ed-form-row">
        <label class="ed-field">查看内容<select name="mode"><option value="latest">查看最新版</option><option value="fixed">查看固定版本</option></select></label>
        <label class="ed-field" data-ed-fixed hidden>固定版本<select name="version" disabled>
          ${diagram.versions.map(item => `<option value="${item.number}">第 ${item.number} 版</option>`).join('')}
        </select></label>
        <label class="ed-field">有效期<select name="expiry"><option value="7">7 天</option><option value="1">1 天</option><option value="30">30 天</option><option value="none">无期限</option><option value="custom">自定义</option></select></label>
        <label class="ed-field" data-ed-expiry hidden>到期时间<input name="expires-at" type="datetime-local" disabled required></label>
        <button class="ed-btn ed-btn-primary" type="submit">生成链接</button>
      </div>` : '<p class="ed-help">保存第一个版本后，就可以创建分享链接。</p>'}
    </form>
    ${manualCopy ? `<label class="ed-field ed-copy-result">分享链接<input name="manual-copy" readonly value="${attr(manualCopy)}"></label>` : ''}
    ${rows ? `<ul class="ed-dialog-list" aria-label="已有链接">${rows}</ul>` : '<p class="ed-help ed-share-empty">暂无分享链接。</p>'}`;
  }

  function renderPeople(diagram, state) {
    const eligible = state.accounts.filter(item => item.active && item.roles.includes('User') && item.id !== diagram.ownerId);
    const linked = new Set(diagram.collaborators.map(item => item.accountId));
    const available = eligible.filter(item => !linked.has(item.id) && !item.roles.includes('Admin'));
    const option = item => `<option value="${attr(item.id)}">${esc(item.name)}（${esc(item.username)}）</option>`;
    const rows = diagram.collaborators.map(member => {
      const user = state.accounts.find(item => item.id === member.accountId);
      const dataset = `data-member-id="${attr(member.accountId)}"`;
      const displayName = user?.name || '原账号';
      return `<li class="ed-dialog-item"><div>
        <strong>${esc(displayName)}</strong><p>${user ? `@${esc(user.username)}` : '—'}${user?.active ? '' : ' · 已停用'}</p>
      </div><div class="ed-action-row">
        <label class="ed-field"><select aria-label="${attr(displayName)}的协作权限" name="member-access" ${dataset}>
          <option value="view" ${member.access === 'view' ? 'selected' : ''}>可查看</option>
          <option value="edit" ${member.access === 'edit' ? 'selected' : ''}>可编辑</option>
        </select></label>
        ${action('remove-member', '移除', {danger: true, data: dataset})}
      </div></li>`;
    }).join('');

    return `${canShare ? `<form class="ed-share-form" data-ed-form="add-member">
      <h3>添加协作者</h3>
      ${available.length ? `<div class="ed-form-row">
        <label class="ed-field">账号<select name="member" required><option value="">选择账号</option>${available.map(option).join('')}</select></label>
        <label class="ed-field">权限<select name="access"><option value="view">可查看</option><option value="edit">可编辑</option></select></label>
        <button class="ed-btn ed-btn-primary" type="submit">添加</button>
      </div>` : '<p class="ed-help">当前没有可以添加的账号。</p>'}
    </form>
    ${rows ? `<ul class="ed-dialog-list" aria-label="已添加的协作者">${rows}</ul>` : '<p class="ed-help ed-share-empty">暂无协作者。</p>'}` : ''}
    ${canTransfer ? `<form class="ed-transfer" data-ed-form="transfer">
      <h3>转交所有权</h3><p class="ed-help">转交后，你将成为可编辑协作者，原有分享链接将失效。</p>
      <div class="ed-form-row">
        <label class="ed-field">接收者<select name="recipient" required><option value="">选择接收者</option>${eligible.map(option).join('')}</select></label>
        <button class="ed-btn ed-btn-danger" type="submit">转交</button>
      </div>
    </form>` : ''}`;
  }

  function mutate(change, message, permission = 'diagram.share') {
    withDiagram(diagramId, account.id, permission, change);
    notice = message;
    ctx.render?.();
  }

  function createLink(values) {
    const now = new Date();
    const expiry = values.get('expiry');
    let expiresAt = null;
    if (expiry === 'custom') {
      const parsed = new Date(values.get('expires-at'));
      if (!Number.isFinite(parsed.getTime()) || parsed <= now) throw new Error('请选择晚于当前时间的到期时间。');
      expiresAt = parsed.toISOString();
    } else if (expiry !== 'none') {
      expiresAt = new Date(now.getTime() + Number(expiry) * 86400000).toISOString();
    }
    mutate((diagram, state, owner) => {
      if (!diagram.versions.length) throw new Error('请先保存流程图。');
      const fixed = values.get('mode') === 'fixed';
      const version = fixed ? diagram.versions.find(item => item.number === Number(values.get('version'))) : null;
      if (fixed && !version) throw new Error('你选择的版本已不可用，请重新选择。');
      diagram.links.unshift({
        id: newId(), createdAt: now.toISOString(), expiresAt, revokedAt: null,
        visits: 0, version: version?.number ?? null, snapshot: version ? structuredClone(version.content) : null,
      });
      logAction(state, owner.id, '创建分享链接', diagram.title);
    }, '只读链接已创建');
  }

  function transfer(recipientId) {
    const recipient = readState().accounts.find(item => item.id === recipientId);
    if (!recipient) return;
    confirmation('转交所有权', `将「${opened.title}」转交给${recipient.name}？你将成为可编辑协作者，已有分享链接会失效。`, '确认转交', {
      danger: true,
      onConfirm: () => {
        mutate((diagram, state, owner) => {
          const nextOwner = state.accounts.find(item => item.id === recipientId);
          if (!nextOwner?.active || !nextOwner.roles.includes('User') || nextOwner.id === owner.id) throw new Error('接收者已不可用。');
          diagram.ownerId = nextOwner.id;
          diagram.folderId = null;
          diagram.collaborators = diagram.collaborators.filter(member => member.accountId !== nextOwner.id && member.accountId !== owner.id);
          diagram.collaborators.push({accountId: owner.id, access: 'edit'});
          revokeLinks(diagram);
          logAction(state, owner.id, '转交所有权', `${diagram.title}给${nextOwner.name}`);
        }, '已转交所有权', 'diagram.transfer');
        dialog.close();
        toast(notice);
      },
    });
  }

  dialog.addEventListener('submit', event => {
    const form = event.target.closest('[data-ed-form]');
    if (!form) return;
    event.preventDefault();
    const values = new FormData(form);
    try {
      if (form.dataset.edForm === 'create-link') createLink(values);
      if (form.dataset.edForm === 'add-member') {
        mutate((diagram, state, owner) => {
          const candidate = state.accounts.find(item => item.id === values.get('member'));
          if (!candidate?.active || candidate.id === owner.id || !candidate.roles.includes('User') || candidate.roles.includes('Admin')) {
            throw new Error('该账号目前无法添加为协作者。');
          }
          if (diagram.collaborators.some(item => item.accountId === candidate.id)) throw new Error('该账号已在协作者列表中。');
          const access = values.get('access') === 'edit' ? 'edit' : 'view';
          diagram.collaborators.push({accountId: candidate.id, access});
          logAction(state, owner.id, '添加协作者', `${diagram.title} · ${candidate.name}`);
        }, '已添加协作者');
      }
      if (form.dataset.edForm === 'transfer') {
        transfer(values.get('recipient'));
        return;
      }
      manualCopy = '';
      renderShare();
    } catch (error) {
      formError(dialog, error.message);
    }
  });

  dialog.addEventListener('change', event => {
    const field = event.target;
    if (field.name === 'mode' || field.name === 'expiry') {
      const wrapper = dialog.querySelector(field.name === 'mode' ? '[data-ed-fixed]' : '[data-ed-expiry]');
      const show = ['fixed', 'custom'].includes(field.value);
      wrapper.hidden = !show;
      wrapper.querySelector('select, input').disabled = !show;
    }
    if (field.name === 'member-access') {
      try {
        mutate((diagram, state, owner) => {
          const member = diagram.collaborators.find(item => item.accountId === field.dataset.memberId);
          if (!member) throw new Error('该协作者已被移除。');
          member.access = field.value === 'edit' ? 'edit' : 'view';
          logAction(state, owner.id, '调整协作权限', diagram.title);
        }, '已更新协作权限');
        renderShare();
      } catch (error) {
        renderShare();
        formError(dialog, error.message);
      }
    }
  });

  dialog.addEventListener('click', async event => {
    const item = event.target.closest('[data-ed-action]');
    if (!item) return;
    const command = item.dataset.edAction;
    if (command === 'links' || command === 'people') {
      section = command;
      manualCopy = '';
      notice = '';
      renderShare();
    }
    if (command === 'copy-link') {
      const url = shareUrl(item.dataset.linkId);
      try {
        await navigator.clipboard.writeText(url);
        notice = '已复制分享链接';
        dialog.querySelector('.ed-notice').textContent = notice;
      } catch {
        manualCopy = url;
        renderShare();
        const field = dialog.querySelector('[name="manual-copy"]');
        field?.focus();
        field?.select();
      }
    }
    if (command === 'revoke') {
      confirmation('撤销分享链接', '撤销后，持有这条链接的人将无法继续访问。其他分享链接仍可使用。', '确认撤销', {
        danger: true,
        onConfirm: () => {
          mutate((diagram, state, owner) => {
            const link = diagram.links.find(entry => entry.id === item.dataset.linkId);
            if (!link || shareStatus(link) !== '有效') throw new Error('这条链接已不可用。');
            link.revokedAt = new Date().toISOString();
            link.snapshot = null;
            logAction(state, owner.id, '撤销分享链接', diagram.title);
          }, '分享链接已撤销');
          renderShare();
        },
      });
    }
    if (command === 'remove-member') {
      confirmation('移除协作者', '移除后，该账号将无法通过协作入口访问这张图。', '确认移除', {
        danger: true,
        onConfirm: () => {
          mutate((diagram, state, owner) => {
            diagram.collaborators = diagram.collaborators.filter(candidate => candidate.accountId !== item.dataset.memberId);
            logAction(state, owner.id, '移除协作者', diagram.title);
          }, '已移除协作者');
          renderShare();
        },
      });
    }
  });
  if (renderShare()) dialog.showModal();
}
