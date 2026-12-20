// 角色与权限静态元数据目录（仅用于前端文案展示与导航辅助，所有真实访问控制均由后端 API 强制判定）
export const roleCatalog = [
  { key: "Guest", label: "访客", note: "持有效分享链接的访问者" },
  { key: "User", label: "注册用户", note: "创建、管理个人流程图与参与协作" },
  { key: "Admin", label: "系统管理员", note: "管理平台用户、角色权限、全站流程图信息与操作日志" },
];

export const permissionCatalog = [
  { key: "diagram.view_shared", label: "查看分享链接", group: "分享访问", roles: ["Guest"] },
  { key: "diagram.create", label: "新建流程图", group: "流程图操作", roles: ["User", "Admin"] },
  { key: "diagram.edit_own", label: "编辑个人流程图", group: "流程图操作", roles: ["User", "Admin"] },
  { key: "diagram.delete_own", label: "删除个人流程图", group: "流程图操作", roles: ["User", "Admin"] },
  { key: "diagram.share", label: "管理分享与协作者", group: "流程图操作", roles: ["User"] },
  { key: "diagram.transfer", label: "转交所有权", group: "流程图操作", roles: ["User"] },
  { key: "diagram.restore", label: "还原回收站流程图", group: "流程图操作", roles: ["User"] },
  { key: "diagram.edit_shared", label: "编辑协作流程图", group: "流程图操作", roles: ["User"] },
  { key: "admin.user_manage", label: "用户与角色权限管理", group: "后台管理", roles: ["Admin"] },
  { key: "admin.metadata_view", label: "查看全站流程图信息", group: "后台管理", roles: ["Admin"] },
  { key: "admin.log_view", label: "查看操作日志", group: "后台管理", roles: ["Admin"] },
];

export function hasPermission(account, key) {
  if (!account || !account.isActive) return false;
  // 管理员账号也保留注册用户身份，但操作范围只按管理员列判断。
  const role = account.roles?.includes("Admin") ? "Admin" : "User";
  if (!permissionCatalog.some((item) => item.key === key && item.roles.includes(role))) return false;
  return Array.isArray(account.permissions) && account.permissions.includes(key);
}
