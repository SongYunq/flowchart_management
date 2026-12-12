// All state in this module is demonstration data scoped to the current browser.
const storageKey = "diagram-workspace-prototype-v1";
const day = 24 * 60 * 60 * 1000;

export const permissionCatalog = [
  { key: "diagram.view_shared", label: "查看分享链接", roles: ["Guest"] },
  { key: "diagram.create", label: "新建流程图", roles: ["User", "Admin"] },
  { key: "diagram.edit_own", label: "编辑本人流程图", roles: ["User", "Admin"] },
  { key: "diagram.delete_own", label: "删除本人流程图", roles: ["User", "Admin"] },
  { key: "diagram.share", label: "管理分享链接与协作者", roles: ["User"] },
  { key: "diagram.transfer", label: "转交所有权", roles: ["User"] },
  { key: "diagram.restore", label: "还原已删除的图", roles: ["User"] },
  { key: "diagram.edit_shared", label: "编辑受邀协作的图", roles: ["User"] },
  { key: "admin.user_manage", label: "管理用户与授权", roles: ["Admin"] },
  { key: "admin.metadata_view", label: "查看全站图文档信息", roles: ["Admin"] },
  { key: "admin.log_view", label: "查询操作日志", roles: ["Admin"] },
];

export function newId() {
  return globalThis.crypto.randomUUID();
}

export function readState() {
  const saved = localStorage.getItem(storageKey);
  if (saved) return JSON.parse(saved);
  const state = seedState();
  writeState(state);
  return state;
}

export function updateState(mutator) {
  const state = readState();
  const result = mutator(state);
  writeState(state);
  return result;
}

function writeState(state) {
  try {
    localStorage.setItem(storageKey, JSON.stringify(state));
  } catch (error) {
    throw new Error("浏览器无法保存演示数据，请检查本地存储是否有足够的空间。", { cause: error });
  }
}

export function getAccess(diagram, account) {
  if (!diagram || diagram.deletedAt || !account?.active) return null;
  if (diagram.ownerId === account.id) return "owner";
  if (account.roles.includes("Admin")) return null;
  return diagram.collaborators.find(({ accountId }) => accountId === account.id)?.access ?? null;
}

export function hasPermission(state, account, key) {
  if (account && !account.active) return false;
  const roles = account?.roles ?? ["Guest"];
  return roles.some(role => state.permissions[role]?.includes(key));
}

export function logAction(state, actorId, action, target) {
  state.logs.unshift({ id: newId(), actorId, action, target, createdAt: new Date().toISOString() });
}

export function diagramContent(diagram) {
  return diagram.versions[0]?.content ?? { nodes: [], edges: [], grid: diagram.grid ?? true };
}

export function contentBytes(content) {
  return new TextEncoder().encode(content.xml ?? JSON.stringify(content)).length;
}

export function revokeLinks(diagram, now = new Date().toISOString()) {
  for (const link of diagram.links) {
    link.revokedAt ??= now;
    link.snapshot = null;
  }
}

function account(id, name, roles = ["User"], active = true) {
  return { id, username: id, name, roles, active, grid: true };
}

function graph(nodes, edges, grid = true) {
  return {
    nodes: nodes.map(([id, label, kind, x, y]) => ({ id, label, kind, x, y })),
    edges: edges.map(([from, to, label]) => label ? { from, to, label } : { from, to }),
    grid,
  };
}

function horizontal(labels) {
  return graph(
    labels.map((label, index) => [`n${index}`, label, ["start", "process", "process", "end"][index], 14 + index * 24, 50]),
    [["n0", "n1"], ["n1", "n2"], ["n2", "n3"]],
    true,
  );
}

function vertical(labels) {
  return graph(
    labels.map((label, index) => [`n${index}`, label, ["start", "process", "io", "end"][index], 50, 14 + index * 24]),
    [["n0", "n1"], ["n1", "n2"], ["n2", "n3"]],
    false,
  );
}

function branched(labels) {
  return graph([
    ["n0", labels[0], "start", 15, 50],
    ["n1", labels[1], "process", 37, 50],
    ["n2", labels[2], "decision", 60, 50],
    ["n3", labels[3], "end", 84, 25],
    ["n4", labels[4], "process", 84, 75],
  ], [
    ["n0", "n1"], ["n1", "n2"], ["n2", "n3", "是"], ["n2", "n4", "否"],
  ]);
}

function seedState() {
  const now = Date.now();
  const ago = days => new Date(now - days * day).toISOString();
  const accounts = [
    account("lin", "林晓"),
    account("chen", "陈屿"),
    account("zhou", "周宁"),
    account("admin", "系统管理员", ["User", "Admin"]),
    account("jiang", "江悦"),
    account("shen", "沈言"),
    account("tang", "唐佳"),
    account("xu", "许言"),
    account("luo", "罗岚", ["User"], false),
    account("zhao", "赵嘉"),
    account("su", "苏禾"),
    account("wen", "温远", ["User"], false),
  ];
  const folders = [
    { id: "product", name: "产品设计", ownerId: "lin", color: "indigo" },
    { id: "course", name: "课程作业", ownerId: "lin", color: "teal" },
    { id: "routine", name: "日常流程", ownerId: "lin", color: "amber" },
    { id: "operations", name: "运维手册", ownerId: "admin", color: "blue" },
  ];
  const permissions = Object.fromEntries(
    ["Guest", "User", "Admin"].map(role => [
      role, permissionCatalog.filter(item => item.roles.includes(role)).map(item => item.key),
    ]),
  );

  function diagram({ id, title, theme, folderId = null, ownerId = "lin", age, content, previous = [], deletedAt = null }) {
    const versions = [content, ...previous].map((snapshot, index, all) => ({
      number: all.length - index,
      createdAt: ago(age + index * 0.2),
      authorId: ownerId,
      content: snapshot,
    }));
    return {
      id, title, ownerId, creatorId: ownerId, folderId, theme,
      createdAt: ago(age + Math.max(2, previous.length)), updatedAt: ago(age),
      deletedAt, bytes: contentBytes(content),
      versions, collaborators: [], links: [],
    };
  }

  const diagrams = [
    diagram({
      id: "registration", title: "用户注册流程", theme: "indigo", folderId: "product", age: 0.05,
      content: branched(["开始", "提交资料", "校验", "注册成功", "重新填写"]),
      previous: [
        horizontal(["开始", "填写资料", "提交表单", "注册成功"]),
        vertical(["开始", "创建账号", "提交资料", "完成"]),
      ],
    }),
    diagram({
      id: "review", title: "需求评审流程", theme: "teal", folderId: "product", age: 0.6,
      content: horizontal(["提交", "评审", "确认范围", "归档"]),
      previous: [horizontal(["提交", "预审", "团队讨论", "结束"])],
    }),
    diagram({
      id: "leave", title: "请假审批流程", theme: "amber", folderId: "routine", age: 1.3,
      content: branched(["开始", "发起申请", "审批", "归档", "退回修改"]),
    }),
    diagram({
      id: "orders", title: "订单处理流程", theme: "rose", folderId: "product", age: 2.1,
      content: horizontal(["下单", "确认付款", "拣货出库", "签收"]),
    }),
    diagram({
      id: "topics", title: "课程选题流程", theme: "blue", folderId: "course", age: 3.8,
      content: vertical(["开始", "查看选题", "提交志愿", "确认结果"]),
    }),
    diagram({
      id: "files", title: "文件归档流程", theme: "violet", folderId: "routine", age: 4.2,
      content: branched(["开始", "整理文件", "齐全", "归档", "补交文件"]),
    }),
    diagram({
      id: "release", title: "发布检查流程", theme: "teal", folderId: "product", age: 5,
      content: vertical(["开始", "执行检查", "确认结果", "发布"]),
    }),
    diagram({
      id: "weekly", title: "周报提交流程", theme: "indigo", age: 6,
      content: horizontal(["开始", "填写周报", "负责人复核", "提交"]),
    }),
    diagram({
      id: "import", title: "数据导入流程", theme: "amber", folderId: "course", age: 7.1,
      content: branched(["开始", "选择文件", "通过", "完成导入", "修正文件"]),
    }),
    diagram({
      id: "permissions", title: "权限配置草图", theme: "violet", folderId: "course", age: 8,
      content: horizontal(["开始", "选择角色", "应用权限", "完成"]),
    }),
    diagram({
      id: "onboarding", title: "入职资料办理流程", theme: "teal", ownerId: "chen", age: 1,
      content: horizontal(["开始", "登记", "核对材料", "完成"]),
    }),
    diagram({
      id: "delivery", title: "课程报告提交路径", theme: "blue", ownerId: "zhou", age: 2,
      content: vertical(["开始", "上传报告", "核对状态", "完成"]),
    }),
    diagram({
      id: "backup", title: "数据备份流程", theme: "violet", ownerId: "admin", folderId: "operations", age: 2.6,
      content: horizontal(["开始", "执行备份", "复查日志", "结束"]),
    }),
    diagram({
      id: "support", title: "服务工单处理", theme: "blue", ownerId: "admin", folderId: "operations", age: 4,
      content: branched(["开始", "提交工单", "解决", "关闭工单", "升级处理"]),
    }),
    diagram({
      id: "old-plan", title: "旧版项目排期", theme: "rose", age: 6, deletedAt: ago(2),
      content: horizontal(["开始", "收集计划", "确认排期", "提交"]),
    }),
    diagram({
      id: "scratch", title: "临时测试流程", theme: "blue", age: 16, deletedAt: ago(9),
      content: vertical(["开始", "选择样本", "执行测试", "结束"]),
    }),
  ];
  const registration = diagrams.find(item => item.id === "registration");
  registration.collaborators = [
    { accountId: "chen", access: "edit" },
    { accountId: "zhou", access: "view" },
  ];
  registration.links = [
    {
      id: "demo-registration-latest", createdAt: ago(1), expiresAt: null, revokedAt: null,
      visits: 7, version: null, snapshot: null,
    },
    {
      id: "demo-registration-v2", createdAt: ago(0.6), expiresAt: ago(-6.4), revokedAt: null,
      visits: 2, version: 2, snapshot: structuredClone(registration.versions[1].content),
    },
  ];
  diagrams.find(item => item.id === "onboarding").collaborators = [{ accountId: "lin", access: "edit" }];
  diagrams.find(item => item.id === "delivery").collaborators = [{ accountId: "lin", access: "view" }];
  const logs = [
    { id: "log-1", actorId: "lin", action: "保存流程图", target: "用户注册流程", createdAt: ago(0.05) },
    { id: "log-2", actorId: "admin", action: "授予角色", target: "陈屿", createdAt: ago(0.3) },
    { id: "log-3", actorId: "lin", action: "创建分享链接", target: "用户注册流程", createdAt: ago(0.6) },
    { id: "log-4", actorId: "chen", action: "保存流程图", target: "入职资料办理流程", createdAt: ago(1) },
    { id: "log-5", actorId: "admin", action: "停用账号", target: "罗岚", createdAt: ago(1.3) },
    { id: "log-6", actorId: "lin", action: "移入回收站", target: "旧版项目排期", createdAt: ago(2) },
    { id: "log-7", actorId: "zhou", action: "保存流程图", target: "课程报告提交路径", createdAt: ago(2.1) },
    { id: "log-8", actorId: "admin", action: "新建账号", target: "江悦", createdAt: ago(3.1) },
    { id: "log-9", actorId: "lin", action: "新建文件夹", target: "课程作业", createdAt: ago(4.3) },
    { id: "log-10", actorId: "admin", action: "重置密码", target: "苏禾", createdAt: ago(5.1) },
    { id: "log-11", actorId: "lin", action: "移入回收站", target: "临时测试流程", createdAt: ago(9) },
  ];

  return { accounts, folders, diagrams, permissions, logs };
}
