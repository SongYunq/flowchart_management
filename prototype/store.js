// 角色与权限静态元数据目录（仅用于前端文案展示与导航辅助，所有真实访问控制均由后端 API 强制判定）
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

export function hasPermission(account, key) {
  if (!account || !account.isActive) return false;
  return Array.isArray(account.permissions) && account.permissions.includes(key);
}
