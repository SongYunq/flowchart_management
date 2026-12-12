import { hasPermission, logAction, newId, permissionCatalog, readState, updateState } from './store.js';

const roleNames = { Guest: '访客', User: '注册用户', Admin: '系统管理员' };
const sections = {
  accounts: {
    title: '用户管理',
    permission: 'admin.user_manage',
  },
  roles: {
    title: '角色与权限',
    description: '权限变更适用于所有持有该角色的账号。',
    permission: 'admin.user_manage',
  },
  metadata: {
    title: '全站图文档',
    description: '管理后台仅提供文档信息。',
    permission: 'admin.metadata_view',
  },
  logs: {
    title: '操作日志',
    permission: 'admin.log_view',
  },
};

const dateFormatter = new Intl.DateTimeFormat('sv-SE', {
  dateStyle: 'short',
  timeStyle: 'short',
});
const pageSize = 8;

function escapeHtml(value) {
  return String(value ?? '').replace(/[&<>"']/g, (char) => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
  })[char]);
}

function displayDate(value) {
  return value ? dateFormatter.format(new Date(value)) : '—';
}

function byteSize(value) {
  if (value == null) return '—';
  if (value < 1024) return `${value} B`;
  if (value < 1024 * 1024) return `${(value / 1024).toFixed(1)} KB`;
  return `${(value / (1024 * 1024)).toFixed(1)} MB`;
}

function matches(query, ...values) {
  const term = query?.trim().toLocaleLowerCase() || '';
  return values.some((value) => String(value ?? '').toLocaleLowerCase().includes(term));
}

function tag(text, accent = false) {
  return `<span class="admin-tag${accent ? ' admin-tag--accent' : ''}">${escapeHtml(text)}</span>`;
}

function rowButton(action, id, text) {
  return `<button type="button" class="admin-btn admin-btn--quiet" data-row-action="${action}"
    data-account-id="${escapeHtml(id)}">${text}</button>`;
}

function cell(value, options = {}) {
  if (options.title) return `<td class="admin-cell-title">${escapeHtml(value)}</td>`;
  return `<td${options.nowrap ? ' class="admin-nowrap"' : ''}>${escapeHtml(value)}</td>`;
}

function table(columns, rows, roleTable = false) {
  return `<div class="admin-table-scroll"><table class="admin-table${roleTable ? ' admin-role-table' : ''}">
    <thead><tr>${columns.map((heading) => `<th scope="col">${heading}</th>`).join('')}</tr></thead>
    <tbody>${rows.map((row) => `<tr>${row}</tr>`).join('')}</tbody>
  </table></div>`;
}

function emptyResults(text) {
  return `<div class="admin-empty"><b>${text}</b><span>试试调整或清除筛选条件。</span></div>`;
}

function showDialog({ title, fields, confirm = '保存', danger = false, save }) {
  const previousFocus = document.activeElement;
  const dialog = document.createElement('dialog');
  dialog.className = 'admin-dialog';
  dialog.setAttribute('aria-labelledby', 'admin-dialog-title');
  dialog.innerHTML = `<form>
    <h2 id="admin-dialog-title">${title}</h2>
    ${fields}
    <p class="admin-error" role="alert" hidden></p>
    <div class="admin-dialog-actions">
      <button type="button" class="admin-btn">取消</button>
      <button type="submit" class="admin-btn admin-btn--${danger ? 'danger' : 'primary'}">${confirm}</button>
    </div>
  </form>`;
  document.body.append(dialog);
  dialog.querySelector('[type="button"]').addEventListener('click', () => dialog.close());
  dialog.addEventListener('close', () => {
    dialog.remove();
    if (previousFocus?.isConnected) previousFocus.focus();
  });
  dialog.querySelector('form').addEventListener('submit', (event) => {
    event.preventDefault();
    const error = save(new FormData(event.currentTarget));
    if (error) {
      const notice = dialog.querySelector('.admin-error');
      notice.hidden = false;
      notice.textContent = error;
      return;
    }
    dialog.close();
  });
  dialog.showModal();
}

export function mountAdmin(root, { section, account, navigate, toast }) {
  const config = sections[section] || sections.accounts;
  let page = 1;
  let filters = {};

  function filterField(name, title, placeholder = '', type = 'search') {
    return `<label class="admin-field admin-${type === 'date' ? 'date' : 'search'}">${title}
      <input class="admin-input" type="${type}" name="${name}" value="${escapeHtml(filters[name])}"
        ${placeholder ? `placeholder="${placeholder}"` : ''}>
    </label>`;
  }

  function filterForm(content) {
    return `<form class="admin-filters" aria-label="筛选结果">${content}
      <button class="admin-btn" type="submit">查询</button>
      <button class="admin-btn admin-btn--quiet" type="button" data-clear-filters>清除筛选</button>
      <p class="admin-filter-error" role="alert" hidden></p>
    </form>`;
  }

  function paginate(items, columns, renderRow, emptyText) {
    const pages = Math.max(1, Math.ceil(items.length / pageSize));
    page = Math.min(page, pages);
    const start = (page - 1) * pageSize;
    const results = items.length
      ? table(columns, items.slice(start, start + pageSize).map((item, offset) => renderRow(item, start + offset)))
      : emptyResults(emptyText);
    return `${results}<nav class="admin-pagination" aria-label="分页">
      <span>共 ${items.length} 条</span>
      <div>
        <button type="button" class="admin-btn" data-admin-page="${page - 1}" ${page === 1 ? 'disabled' : ''}>上一页</button>
        <span>${page} / ${pages}</span>
        <button type="button" class="admin-btn" data-admin-page="${page + 1}" ${page === pages ? 'disabled' : ''}>下一页</button>
      </div>
    </nav>`;
  }

  function accountsPage(state) {
    const users = state.accounts.filter((user) => matches(filters.query, user.name, user.username)
      && (!filters.status || (filters.status === 'active') === user.active));
    const statusSelect = `<label class="admin-field">账号状态
      <select class="admin-input" name="status">
        <option value="">全部状态</option>
        <option value="active" ${filters.status === 'active' ? 'selected' : ''}>正常</option>
        <option value="inactive" ${filters.status === 'inactive' ? 'selected' : ''}>已停用</option>
      </select>
    </label>`;
    return filterForm(filterField('query', '搜索用户', '输入名称或账号') + statusSelect)
      + paginate(users, ['用户', '角色', '状态', '操作'], (user, offset) => `
        <td><div class="admin-person">
          <span class="admin-avatar" data-tone="${offset % 4}" aria-hidden="true">${escapeHtml([...user.name][0])}</span>
          <div><div class="admin-cell-title">${escapeHtml(user.name)}</div>
            <div class="admin-secondary">${escapeHtml(user.username)}</div></div>
        </div></td>
        <td>${user.roles.map((role) => tag(roleNames[role] || role, role === 'Admin')).join('')}</td>
        <td><span class="admin-status admin-status--${user.active ? 'good' : 'off'}">${user.active ? '正常' : '已停用'}</span></td>
        <td><div class="admin-row-actions">
          ${rowButton('roles', user.id, '分配角色')}
          ${rowButton('reset', user.id, '重置密码')}
          ${rowButton('status', user.id, user.active ? '停用' : '启用')}
        </div></td>`, '没有找到匹配的账号');
  }

  function rolesPage(state) {
    const roles = Object.keys(roleNames);
    const columns = ['权限点', ...roles.map((role) => `${roleNames[role]} <span class="admin-role-code">${role}</span>`)];
    const rows = permissionCatalog.map(({ key, label, roles: allowedRoles }) => {
      const permissions = roles.map((role) => {
        if (!allowedRoles.includes(role)) return '<td><span class="admin-permission-absent" aria-label="不可分配">—</span></td>';
        const enabled = state.permissions[role].includes(key);
        return `<td><button type="button" role="switch" class="admin-permission" aria-checked="${enabled}"
          aria-label="${roleNames[role]}：${escapeHtml(label)}" data-permission-role="${role}" data-permission-key="${escapeHtml(key)}"></button></td>`;
      });
      return `<td><div class="admin-cell-title">${escapeHtml(label)}</div><div class="admin-secondary">${escapeHtml(key)}</div></td>${permissions.join('')}`;
    });
    return `<p class="admin-note">开关变更立即生效，「—」表示该权限无法分配给对应角色。</p>${table(columns, rows, true)}`;
  }

  function metadataPage(state) {
    const people = new Map(state.accounts.map((user) => [user.id, user]));
    const items = state.diagrams.map(({ title, creatorId, bytes, createdAt, updatedAt }) => ({
      title, creator: people.get(creatorId)?.name || '未知', bytes, createdAt, updatedAt,
    })).filter((diagram) => matches(filters.query, diagram.title, diagram.creator))
      .sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));
    return filterForm(filterField('query', '搜索图文档', '输入标题或创建者'))
      + paginate(items, ['标题', '创建者', '文件大小', '创建时间', '更新时间'], (diagram) => [
        cell(diagram.title, { title: true }), cell(diagram.creator), cell(byteSize(diagram.bytes), { nowrap: true }),
        cell(displayDate(diagram.createdAt), { nowrap: true }), cell(displayDate(diagram.updatedAt), { nowrap: true }),
      ].join(''), '没有找到匹配的图文档');
  }

  function logsPage(state) {
    const people = new Map(state.accounts.map((user) => [user.id, user]));
    const start = filters.from ? new Date(`${filters.from}T00:00:00`) : null;
    const end = filters.to ? new Date(`${filters.to}T00:00:00`) : null;
    if (end) end.setDate(end.getDate() + 1);
    const entries = state.logs.map((entry) => ({
      ...entry,
      operator: people.get(entry.actorId)?.name || (entry.actorId === 'guest' ? '访客' : '系统'),
      username: people.get(entry.actorId)?.username || '',
    })).filter((entry) => {
      const date = new Date(entry.createdAt);
      return matches(filters.operator, entry.operator, entry.username) && matches(filters.target, entry.target)
        && (!start || date >= start) && (!end || date < end);
    }).sort((a, b) => b.createdAt.localeCompare(a.createdAt));
    return filterForm(
      filterField('operator', '操作人', '输入姓名或账号') + filterField('target', '对象', '输入对象名称')
      + filterField('from', '开始日期', '', 'date') + filterField('to', '结束日期', '', 'date'),
    ) + paginate(entries, ['操作人', '操作', '对象', '发生时间'], (entry) => [
      cell(entry.operator, { title: true }), cell(entry.action), cell(entry.target), cell(displayDate(entry.createdAt), { nowrap: true }),
    ].join(''), '没有匹配的操作记录');
  }

  const pageBySection = { accounts: accountsPage, roles: rolesPage, metadata: metadataPage, logs: logsPage };
  const pageContent = pageBySection[section] || accountsPage;

  function draw() {
    const state = readState();
    const current = state.accounts.find((user) => user.id === account.id);
    const permitted = current?.active && hasPermission(state, current, config.permission);
    if (!permitted) {
      root.innerHTML = `<section class="admin-page"><div class="admin-panel admin-empty">
        <b>无法打开${config.title}</b><span>当前账号没有查看此页面的权限。</span>
        <button type="button" class="admin-btn" data-admin-back>返回个人工作台</button>
      </div></section>`;
      return;
    }
    root.innerHTML = `<section class="admin-page">
      <header class="admin-heading">
        <div><h1>${config.title}</h1>${config.description ? `<p>${config.description}</p>` : ''}</div>
        ${section === 'accounts' ? '<button type="button" class="admin-btn admin-btn--primary" data-admin-add><span aria-hidden="true">＋</span> 新增用户</button>' : ''}
      </header>
      <div class="admin-panel">${pageContent(state)}</div>
    </section>`;
  }

  function writeAccountChange(action, target, apply) {
    let error;
    try {
      error = updateState((state) => {
        const current = state.accounts.find((user) => user.id === account.id);
        if (!current?.active || !hasPermission(state, current, 'admin.user_manage')) {
          return '当前账号无权执行此操作。';
        }
        const failure = apply(state);
        if (failure) return failure;
        logAction(state, account.id, action, target);
        return null;
      });
    } catch {
      return '无法保存演示数据。请检查浏览器存储后重试。';
    }
    if (error) return error;
    draw();
    toast(`${action}成功`);
    return null;
  }

  function addAccount() {
    showDialog({
      title: '新增用户',
      confirm: '创建账号',
      fields: `<label class="admin-field">显示名称<input class="admin-input" name="name" required maxlength="24" autofocus placeholder="例如 李然"></label>
        <label class="admin-field">账号<input class="admin-input" name="username" required minlength="3" maxlength="24" pattern="[A-Za-z0-9_]{3,24}" placeholder="3–24 位英文字母、数字或下划线"></label>
        <p>新账号默认授予注册用户角色。</p>`,
      save(form) {
        const name = form.get('name').trim();
        const username = form.get('username').trim().toLowerCase();
        if (!name) return '请输入显示名称。';
        return writeAccountChange('创建账号', username, (state) => {
          if (state.accounts.some((user) => user.username.toLowerCase() === username)) {
            return '这个账号已存在，请换一个账号。';
          }
          state.accounts.push({ id: newId(), username, name, roles: ['User'], active: true, grid: true });
          filters = {};
          page = Math.ceil(state.accounts.length / pageSize);
          return null;
        });
      },
    });
  }

  function accountAction(action, id) {
    const user = readState().accounts.find((candidate) => candidate.id === id);
    if (!user) {
      toast('这个账号已不存在');
      draw();
      return;
    }
    const description = `<p>${escapeHtml(user.name)} · ${escapeHtml(user.username)}</p>`;
    if (action === 'roles') {
      showDialog({
        title: '分配角色',
        fields: `${description}
          <label class="admin-checkline"><input type="checkbox" checked disabled> 注册用户（User）</label>
          <label class="admin-checkline"><input type="checkbox" name="admin" ${user.roles.includes('Admin') ? 'checked' : ''}> 系统管理员（Admin）</label>
          <p>所有账号保留注册用户角色。访客身份通过分享链接取得。</p>`,
        save(form) {
          return writeAccountChange('更新角色', user.username, (state) => {
            const target = state.accounts.find((candidate) => candidate.id === user.id);
            if (!target) return '这个账号已不存在。';
            target.roles = form.has('admin') ? ['User', 'Admin'] : ['User'];
            return null;
          });
        },
      });
    }
    if (action === 'status') {
      const label = user.active ? '停用账号' : '启用账号';
      showDialog({
        title: label,
        fields: `${description}<p>${user.active ? '停用后，此账号无法继续使用系统。' : '启用后，此账号可以重新登录。'}</p>`,
        confirm: label,
        danger: user.active,
        save() {
          return writeAccountChange(label, user.username, (state) => {
            const target = state.accounts.find((candidate) => candidate.id === user.id);
            if (!target) return '这个账号已不存在。';
            target.active = !user.active;
            return null;
          });
        },
      });
    }
    if (action === 'reset') {
      showDialog({
        title: '重置密码',
        fields: `${description}<p>这里只演示重置流程，账号的实际登录密码不会改变。</p>`,
        confirm: '确认重置',
        save() {
          toast('已完成密码重置演示');
          return null;
        },
      });
    }
  }

  root.addEventListener('submit', (event) => {
    if (!event.target.matches('.admin-filters')) return;
    event.preventDefault();
    const form = event.target;
    const nextFilters = Object.fromEntries(new FormData(form));
    if (nextFilters.from && nextFilters.to && nextFilters.from > nextFilters.to) {
      const error = form.querySelector('.admin-filter-error');
      error.hidden = false;
      error.textContent = '结束日期应晚于或等于开始日期。';
      return;
    }
    filters = nextFilters;
    page = 1;
    draw();
  });

  root.addEventListener('click', (event) => {
    const button = event.target.closest('button');
    if (!button || !root.contains(button)) return;
    if (button.hasAttribute('data-admin-back')) navigate('mine');
    if (button.hasAttribute('data-admin-add')) addAccount();
    if (button.hasAttribute('data-clear-filters')) {
      filters = {};
      page = 1;
      draw();
    }
    if (button.dataset.adminPage) {
      page = Number(button.dataset.adminPage);
      draw();
    }
    if (button.dataset.rowAction) accountAction(button.dataset.rowAction, button.dataset.accountId);
    const { permissionRole, permissionKey } = button.dataset;
    if (permissionRole && permissionKey) {
      const permission = permissionCatalog.find((entry) => entry.key === permissionKey);
      if (!permission?.roles.includes(permissionRole)) return;
      const enabled = button.getAttribute('aria-checked') === 'true';
      const error = writeAccountChange(enabled ? '停用权限' : '启用权限', `${roleNames[permissionRole]} · ${permission.label}`, (state) => {
        const keys = state.permissions[permissionRole];
        if (enabled) state.permissions[permissionRole] = keys.filter((key) => key !== permissionKey);
        else if (!keys.includes(permissionKey)) keys.push(permissionKey);
        return null;
      });
      if (error) toast(error);
      else {
        const replacement = Array.from(root.querySelectorAll('.admin-permission')).find((control) =>
          control.dataset.permissionRole === permissionRole && control.dataset.permissionKey === permissionKey);
        replacement?.focus();
      }
    }
  });

  draw();
}
