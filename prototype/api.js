const tokenStorageKey = "flowchart-system-access-token";

let unauthorizedListener = null;

export class ApiError extends Error {
  constructor(status, code, message, errors = null, details = null) {
    super(message || "请求处理失败，请稍后重试。");
    this.name = "ApiError";
    this.status = status;
    this.code = code || "UNKNOWN_ERROR";
    this.errors = errors;
    this.details = details;
  }
}

export function getAccessToken() {
  return sessionStorage.getItem(tokenStorageKey) || "";
}

export function setAccessToken(token) {
  if (token) {
    sessionStorage.setItem(tokenStorageKey, token);
  } else {
    sessionStorage.removeItem(tokenStorageKey);
  }
}

export function clearAccessToken() {
  sessionStorage.removeItem(tokenStorageKey);
}

export function onUnauthorized(listener) {
  unauthorizedListener = listener;
}

function buildQuery(params = {}) {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null && String(value).trim() !== "") {
      search.set(key, String(value).trim());
    }
  }
  const str = search.toString();
  return str ? `?${str}` : "";
}

export async function apiRequest(path, { method = "GET", body, query, skipAuthRedirect = false } = {}) {
  const headers = { Accept: "application/json" };
  const token = getAccessToken();
  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }

  let payload = undefined;
  if (body instanceof FormData) {
    payload = body;
  } else if (body !== undefined) {
    headers["Content-Type"] = "application/json";
    payload = JSON.stringify(body);
  }

  let response;
  try {
    response = await fetch(`/api/v1${path}${buildQuery(query)}`, {
      method,
      headers,
      body: payload,
      cache: "no-store",
    });
  } catch {
    throw new ApiError(0, "NETWORK_ERROR", "网络连接中断，请稍后重试。");
  }

  if (response.status === 204 || (method === "HEAD" && response.ok)) {
    return null;
  }

  let data = null;
  const contentType = response.headers.get("content-type") || "";
  if (method !== "HEAD" && contentType.includes("application/json")) {
    try {
      data = await response.json();
    } catch {
      data = null;
    }
  }

  if (!response.ok) {
    const code = data?.code || "HTTP_ERROR";
    const fieldMsg = data?.errors
      ? Object.values(data.errors).flat().find(Boolean)
      : null;
    const message = [fieldMsg, data?.message].find((msg) => typeof msg === "string" && /[\u4e00-\u9fff]/.test(msg))
      || "操作未能完成，请稍后重试。";

    if (
      !skipAuthRedirect &&
      (response.status === 401 || code === "ACCOUNT_DISABLED") &&
      token
    ) {
      clearAccessToken();
      unauthorizedListener?.(message);
    }

    throw new ApiError(response.status, code, message, data?.errors ?? null, data?.details ?? null);
  }

  return data;
}

export const api = {
  // 认证与个人账号
  login: (username, password) =>
    apiRequest("/auth/login", {
      method: "POST",
      body: { username, password },
      skipAuthRedirect: true,
    }),
  logout: () => apiRequest("/auth/logout", { method: "POST", skipAuthRedirect: true }),
  getMe: () => apiRequest("/users/me", { skipAuthRedirect: true }),
  changePassword: (currentPassword, newPassword) =>
    apiRequest("/users/me/password", {
      method: "PUT",
      body: { currentPassword, newPassword },
      skipAuthRedirect: true,
    }),
  updatePreferences: (defaultShowGrid) =>
    apiRequest("/users/me/preferences", {
      method: "PATCH",
      body: { defaultShowGrid },
    }),
  lookupUsers: (params) => apiRequest("/users/lookup", { query: params }),

  // 文件夹
  listFolders: () => apiRequest("/folders"),
  createFolder: (name, color) =>
    apiRequest("/folders", { method: "POST", body: { name, color } }),
  updateFolder: (folderId, name, color) =>
    apiRequest(`/folders/${folderId}`, { method: "PATCH", body: { name, color } }),
  deleteFolder: (folderId) =>
    apiRequest(`/folders/${folderId}`, { method: "DELETE" }),

  // 图文档与导入导出
  listDiagrams: (params) => apiRequest("/diagrams", { query: params }),
  createDiagram: ({ title, folderId = null, theme }) =>
    apiRequest("/diagrams", {
      method: "POST",
      body: { title, folderId: folderId || null, theme },
    }),
  importDiagram: (file, folderId = null, title = "") => {
    const form = new FormData();
    form.append("file", file);
    if (folderId) form.append("folderId", folderId);
    if (title) form.append("title", title);
    return apiRequest("/diagrams/import", { method: "POST", body: form });
  },
  getDiagram: (diagramId) => apiRequest(`/diagrams/${diagramId}`),
  saveDiagramContent: (diagramId, payload) =>
    apiRequest(`/diagrams/${diagramId}/content`, { method: "PUT", body: payload }),
  renameDiagram: (diagramId, title) =>
    apiRequest(`/diagrams/${diagramId}`, { method: "PATCH", body: { title } }),
  moveDiagramFolder: (diagramId, folderId) =>
    apiRequest(`/diagrams/${diagramId}/folder`, {
      method: "PUT",
      body: { folderId: folderId || null },
    }),
  copyDiagram: (diagramId, { title, folderId = null } = {}) =>
    apiRequest(`/diagrams/${diagramId}/copy`, {
      method: "POST",
      body: { title, folderId: folderId || null },
    }),
  moveToRecycleBin: (diagramId) =>
    apiRequest(`/diagrams/${diagramId}`, { method: "DELETE" }),

  async downloadRawDrawio(diagramId, fallbackTitle = "diagram") {
    const token = getAccessToken();
    const headers = token ? { Authorization: `Bearer ${token}` } : {};
    let response;
    try {
      response = await fetch(`/api/v1/diagrams/${diagramId}/export`, {
        method: "GET",
        headers,
        cache: "no-store",
      });
    } catch {
      throw new ApiError(0, "NETWORK_ERROR", "网络连接中断，请稍后重新导出。");
    }
    if (!response.ok) {
      let msg = "导出 .drawio 文件失败。";
      try {
        const err = await response.json();
        msg = err?.message || msg;
      } catch {
        // ignore
      }
      throw new ApiError(response.status, "EXPORT_FAILED", msg);
    }
    const blob = await response.blob();
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = `${fallbackTitle}.drawio`;
    document.body.append(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1500);
  },

  // 历史版本与回收站
  listVersions: (diagramId) => apiRequest(`/diagrams/${diagramId}/versions`),
  getVersion: (diagramId, versionNumber) =>
    apiRequest(`/diagrams/${diagramId}/versions/${versionNumber}`),
  rollbackVersion: (diagramId, versionNumber, thumbnail = null) =>
    apiRequest(`/diagrams/${diagramId}/versions/${versionNumber}/rollback`, {
      method: "POST",
      body: { thumbnail },
    }),
  listRecycleBin: (page = 1, pageSize = 8, keyword = "") =>
    apiRequest("/recycle-bin/diagrams", { query: { page, pageSize, keyword } }),
  restoreDiagram: (diagramId) =>
    apiRequest(`/recycle-bin/diagrams/${diagramId}/restore`, { method: "POST" }),
  purgeDiagram: (diagramId, confirmation) =>
    apiRequest(`/recycle-bin/diagrams/${diagramId}`, {
      method: "DELETE",
      body: { confirmation },
    }),

  // 分享、协作与所有权
  listShareLinks: (diagramId) => apiRequest(`/diagrams/${diagramId}/share-links`),
  createShareLink: (diagramId, payload) =>
    apiRequest(`/diagrams/${diagramId}/share-links`, { method: "POST", body: payload }),
  revokeShareLink: (diagramId, linkId) =>
    apiRequest(`/diagrams/${diagramId}/share-links/${linkId}`, { method: "DELETE" }),
  getPublicShare: (token) =>
    apiRequest(`/shares/${encodeURIComponent(token)}`, { skipAuthRedirect: true }),
  checkPublicShare: (token) =>
    apiRequest(`/shares/${encodeURIComponent(token)}`, { method: "HEAD", skipAuthRedirect: true }),
  listCollaborators: (diagramId) => apiRequest(`/diagrams/${diagramId}/collaborators`),
  addCollaborator: (diagramId, userId, accessLevel) =>
    apiRequest(`/diagrams/${diagramId}/collaborators`, {
      method: "POST",
      body: { userId, accessLevel },
    }),
  updateCollaborator: (diagramId, userId, accessLevel) =>
    apiRequest(`/diagrams/${diagramId}/collaborators/${userId}`, {
      method: "PATCH",
      body: { accessLevel },
    }),
  removeCollaborator: (diagramId, userId) =>
    apiRequest(`/diagrams/${diagramId}/collaborators/${userId}`, { method: "DELETE" }),
  transferOwnership: (diagramId, newOwnerId) =>
    apiRequest(`/diagrams/${diagramId}/transfer`, {
      method: "POST",
      body: { newOwnerId },
    }),

  // 管理后台
  adminListUsers: (params) => apiRequest("/admin/users", { query: params }),
  adminCreateUser: (payload) =>
    apiRequest("/admin/users", { method: "POST", body: payload }),
  adminUpdateUserStatus: (userId, isActive) =>
    apiRequest(`/admin/users/${userId}/status`, {
      method: "PATCH",
      body: { isActive },
    }),
  adminResetPassword: (userId, newPassword) =>
    apiRequest(`/admin/users/${userId}/password`, {
      method: "PUT",
      body: { newPassword },
    }),
  adminAssignRoles: (userId, roles) =>
    apiRequest(`/admin/users/${userId}/roles`, {
      method: "PUT",
      body: { roles },
    }),
  adminGetRolesMatrix: () => apiRequest("/admin/roles"),
  adminUpdateRolePermissions: (roleCode, enabledPermissions) =>
    apiRequest(`/admin/roles/${encodeURIComponent(roleCode)}/permissions`, {
      method: "PUT",
      body: { enabledPermissions },
    }),
  adminListDiagrams: (params) => apiRequest("/admin/diagrams", { query: params }),
  adminListAuditLogs: (params) => apiRequest("/admin/audit-logs", { query: params }),
};
