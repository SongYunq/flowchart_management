// 浏览器本地演示数据层（数据仅存于当前浏览器 localStorage）
const storageKey = "diagram-workspace-prototype-v2";
const day = 24 * 60 * 60 * 1000;

export const roleCatalog = [
  { key: "Guest", label: "访客", note: "持有效分享链接的匿名访问者" },
  { key: "User", label: "注册用户", note: "拥有并管理个人流程图与授权协作" },
  { key: "Admin", label: "系统管理员", note: "平台账号、角色授权、元数据与审计管理" },
];

export const permissionCatalog = [
  { key: "diagram.view_shared", label: "查看分享链接", group: "匿名分享", roles: ["Guest"] },
  { key: "diagram.create", label: "新建流程图", group: "图文档生命周期", roles: ["User", "Admin"] },
  { key: "diagram.edit_own", label: "编辑本人流程图", group: "图文档生命周期", roles: ["User", "Admin"] },
  { key: "diagram.delete_own", label: "删除本人流程图", group: "图文档生命周期", roles: ["User", "Admin"] },
  { key: "diagram.share", label: "管理分享链接与协作者", group: "图文档生命周期", roles: ["User"] },
  { key: "diagram.transfer", label: "转交所有权", group: "图文档生命周期", roles: ["User"] },
  { key: "diagram.restore", label: "还原已删除的图", group: "图文档生命周期", roles: ["User"] },
  { key: "diagram.edit_shared", label: "编辑受邀协作的图", group: "图文档生命周期", roles: ["User"] },
  { key: "admin.user_manage", label: "管理用户与角色授权", group: "系统管理", roles: ["Admin"] },
  { key: "admin.metadata_view", label: "查看全站图文档元数据", group: "系统管理", roles: ["Admin"] },
  { key: "admin.log_view", label: "查询操作日志", group: "系统管理", roles: ["Admin"] },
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
    throw new Error("浏览器无法保存演示数据，请检查本地存储空间。", { cause: error });
  }
}

export function getAccess(diagram, account) {
  if (!diagram || diagram.deletedAt || !account?.active) return null;
  if (diagram.ownerId === account.id) return "owner";
  // 严格遵循角色边界：管理员不可借助管理角色访问他人图形内容
  if (account.roles.includes("Admin")) return null;
  return diagram.collaborators.find(({ accountId }) => accountId === account.id)?.access ?? null;
}

export function hasPermission(state, account, key) {
  if (account && !account.active) return false;
  const roles = account?.roles ?? ["Guest"];
  return roles.some((role) => state.permissions[role]?.includes(key));
}

export function logAction(state, actorId, action, target) {
  state.logs.unshift({
    id: newId(),
    actorId,
    action,
    target,
    createdAt: new Date().toISOString(),
  });
}

export function diagramContent(diagram) {
  return diagram.versions[0]?.content ?? { nodes: [], edges: [], grid: diagram.grid ?? true };
}

export function contentBytes(content) {
  return new TextEncoder().encode(content.xml ?? JSON.stringify(content)).length;
}

export function linkStatus(link, nowMs = Date.now()) {
  if (link.revokedAt) return "revoked";
  if (link.expiresAt && Date.parse(link.expiresAt) <= nowMs) return "expired";
  return "active";
}

export function activeLinkCount(diagram) {
  const now = Date.now();
  return (diagram.links || []).filter((link) => linkStatus(link, now) === "active").length;
}

export function revokeLinks(diagram, now = new Date().toISOString()) {
  for (const link of diagram.links) {
    link.revokedAt ??= now;
    link.snapshot = null;
  }
}

export function cleanupExpiredSnapshots(state) {
  const now = Date.now();
  let changed = false;
  for (const diagram of state.diagrams) {
    for (const link of diagram.links) {
      if (link.snapshot && linkStatus(link, now) !== "active") {
        link.snapshot = null;
        changed = true;
      }
    }
  }
  return changed;
}

function account(id, name, roles = ["User"], active = true) {
  return { id, username: id, name, roles, active, grid: true, password: "demo1234" };
}

function graph(nodes, edges, grid = true) {
  return {
    nodes: nodes.map(([id, label, kind, x, y]) => ({ id, label, kind, x, y })),
    edges: edges.map(([from, to, label]) => (label ? { from, to, label } : { from, to })),
    grid,
  };
}

function horizontal(labels) {
  return graph(
    labels.map((label, index) => [
      `n${index}`,
      label,
      ["start", "process", "process", "end"][index],
      14 + index * 24,
      50,
    ]),
    [["n0", "n1"], ["n1", "n2"], ["n2", "n3"]],
    true,
  );
}

function vertical(labels) {
  return graph(
    labels.map((label, index) => [
      `n${index}`,
      label,
      ["start", "process", "io", "end"][index],
      50,
      14 + index * 24,
    ]),
    [["n0", "n1"], ["n1", "n2"], ["n2", "n3"]],
    false,
  );
}

function branched(labels) {
  return graph(
    [
      ["n0", labels[0], "start", 14, 50],
      ["n1", labels[1], "process", 36, 50],
      ["n2", labels[2], "decision", 59, 50],
      ["n3", labels[3], "end", 85, 26],
      ["n4", labels[4], "process", 85, 74],
    ],
    [
      ["n0", "n1"],
      ["n1", "n2"],
      ["n2", "n3", "是"],
      ["n2", "n4", "否"],
    ],
  );
}

function seedState() {
  const now = Date.now();
  const ago = (days) => new Date(now - days * day).toISOString();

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
    { id: "product", name: "产品设计", ownerId: "lin", color: "teal" },
    { id: "course", name: "课程作业", ownerId: "lin", color: "cobalt" },
    { id: "routine", name: "日常流程", ownerId: "lin", color: "amber" },
    { id: "operations", name: "运维手册", ownerId: "admin", color: "cobalt" },
  ];

  const permissions = Object.fromEntries(
    ["Guest", "User", "Admin"].map((role) => [
      role,
      permissionCatalog.filter((item) => item.roles.includes(role)).map((item) => item.key),
    ]),
  );

  function diagram({
    id,
    title,
    theme,
    folderId = null,
    ownerId = "lin",
    age,
    content,
    previous = [],
    deletedAt = null,
  }) {
    const versions = [content, ...previous].map((snapshot, index, all) => ({
      number: all.length - index,
      createdAt: ago(age + index * 0.2),
      authorId: ownerId,
      content: snapshot,
    }));
    return {
      id,
      title,
      ownerId,
      creatorId: ownerId,
      folderId,
      theme,
      createdAt: ago(age + Math.max(2, previous.length)),
      updatedAt: ago(age),
      deletedAt,
      grid: content.grid ?? true,
      bytes: contentBytes(content),
      versions,
      collaborators: [],
      links: [],
    };
  }

  const diagrams = [
    diagram({
      id: "registration",
      title: "用户注册流程",
      theme: "teal",
      folderId: "product",
      age: 0.05,
      content: branched(["开始", "提交资料", "校验通过", "注册成功", "重新填写"]),
      previous: [
        horizontal(["开始", "填写资料", "提交表单", "注册成功"]),
        vertical(["开始", "创建账号", "提交资料", "完成"]),
      ],
    }),
    diagram({
      id: "review",
      title: "需求评审流程",
      theme: "cobalt",
      folderId: "product",
      age: 0.6,
      content: horizontal(["提交需求", "方案评审", "确认范围", "归档立项"]),
      previous: [horizontal(["提交", "预审", "团队讨论", "结束"])],
    }),
    diagram({
      id: "leave",
      title: "请假审批流程",
      theme: "amber",
      folderId: "routine",
      age: 1.3,
      content: branched(["开始", "发起申请", "主管审批", "人事归档", "退回修改"]),
    }),
    diagram({
      id: "orders",
      title: "订单处理流程",
      theme: "terracotta",
      folderId: "product",
      age: 2.1,
      content: horizontal(["买家下单", "确认付款", "拣货出库", "确认签收"]),
    }),
    diagram({
      id: "topics",
      title: "课程选题流程",
      theme: "cobalt",
      folderId: "course",
      age: 3.8,
      content: vertical(["开始", "浏览题目", "提交志愿", "确认选题"]),
    }),
    diagram({
      id: "files",
      title: "文件归档流程",
      theme: "indigo",
      folderId: "routine",
      age: 4.2,
      content: branched(["开始", "整理材料", "材料齐全", "正式归档", "通知补交"]),
    }),
    diagram({
      id: "release",
      title: "发布检查流程",
      theme: "teal",
      folderId: "product",
      age: 5,
      content: vertical(["开始", "执行检查", "核验清单", "正式发布"]),
    }),
    diagram({
      id: "weekly",
      title: "周报提交流程",
      theme: "slate",
      age: 6,
      content: horizontal(["开始", "撰写周报", "负责人复核", "提交汇总"]),
    }),
    diagram({
      id: "import",
      title: "数据导入流程",
      theme: "amber",
      folderId: "course",
      age: 7.1,
      content: branched(["开始", "选择文件", "格式校验", "完成导入", "修正错误"]),
    }),
    diagram({
      id: "permissions",
      title: "权限配置草图",
      theme: "indigo",
      folderId: "course",
      age: 8,
      content: horizontal(["开始", "选择角色", "配置权限点", "保存生效"]),
    }),
    diagram({
      id: "onboarding",
      title: "入职资料办理流程",
      theme: "teal",
      ownerId: "chen",
      age: 1,
      content: horizontal(["开始", "信息登记", "核对材料", "办理完成"]),
    }),
    diagram({
      id: "delivery",
      title: "课程报告提交路径",
      theme: "cobalt",
      ownerId: "zhou",
      age: 2,
      content: vertical(["开始", "上传报告", "核对格式", "提交完成"]),
    }),
    diagram({
      id: "backup",
      title: "数据备份流程",
      theme: "slate",
      ownerId: "admin",
      folderId: "operations",
      age: 2.6,
      content: horizontal(["开始", "执行备份", "复查日志", "结束"]),
    }),
    diagram({
      id: "support",
      title: "服务工单处理",
      theme: "cobalt",
      ownerId: "admin",
      folderId: "operations",
      age: 4,
      content: branched(["开始", "受理工单", "问题解决", "关闭工单", "升级排查"]),
    }),
    diagram({
      id: "old-plan",
      title: "旧版项目排期",
      theme: "terracotta",
      age: 6,
      deletedAt: ago(2),
      content: horizontal(["开始", "收集计划", "确认排期", "提交"]),
    }),
    diagram({
      id: "scratch",
      title: "临时测试流程",
      theme: "cobalt",
      age: 16,
      deletedAt: ago(9),
      content: vertical(["开始", "选择样本", "执行测试", "结束"]),
    }),
  ];

  const registration = diagrams.find((item) => item.id === "registration");
  registration.collaborators = [
    { accountId: "chen", access: "edit" },
    { accountId: "zhou", access: "view" },
  ];
  registration.links = [
    {
      id: "demo-registration-latest",
      createdAt: ago(1),
      expiresAt: null,
      revokedAt: null,
      visits: 7,
      version: null,
      snapshot: null,
    },
    {
      id: "demo-registration-v2",
      createdAt: ago(0.6),
      expiresAt: ago(-6.4),
      revokedAt: null,
      visits: 2,
      version: 2,
      snapshot: structuredClone(registration.versions[1].content),
    },
  ];
  diagrams.find((item) => item.id === "onboarding").collaborators = [{ accountId: "lin", access: "edit" }];
  diagrams.find((item) => item.id === "delivery").collaborators = [{ accountId: "lin", access: "view" }];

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
