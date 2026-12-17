const maxThumbnailBytes = 240 * 1024;
const maxSnapshotExportXmlLength = 450_000;
const saveSnapshotTimeoutMs = 2500;

export function buildBlankDrawioXml(showGrid = true) {
  const gridFlag = showGrid ? 1 : 0;
  return `<mxfile host="localhost" agent="FlowchartSystem" version="24.0.0" type="embed"><diagram id="page-1" name="第 1 页"><mxGraphModel dx="1040" dy="640" grid="${gridFlag}" gridSize="10" guides="1" tooltips="1" connect="1" arrows="1" fold="1" page="1" pageScale="1" pageWidth="827" pageHeight="1169" math="0" shadow="0"><root><mxCell id="0"/><mxCell id="1" parent="0"/></root></mxGraphModel></diagram></mxfile>`;
}

export function extractGridFromXml(xml, fallback = true) {
  if (typeof xml !== "string") return fallback;
  const match = xml.match(/<mxGraphModel\b[^>]*\bgrid="([01])"/i);
  return match ? match[1] === "1" : fallback;
}

function buildDrawioEmbedUrl({ readonly }) {
  const params = new URLSearchParams({
    embed: "1",
    proto: "json",
    offline: "1",
    stealth: "1",
    lockdown: "1",
    plugins: "0",
    spin: "1",
    noSaveBtn: "1",
    noExitBtn: "1",
    saveAndExit: "0",
    lang: "zh",
  });
  if (readonly) {
    params.set("chrome", "0");
    params.set("nav", "1");
    params.set("close", "0");
  } else {
    params.set("ui", "kennedy");
    params.set("libraries", "1");
  }
  return `/vendor/drawio/webapp/index.html?${params.toString()}`;
}

export function mountDrawioBridge(
  container,
  {
    readonly = false,
    initialXml = null,
    showGrid = true,
    onDirtyChange,
    onSaveShortcut,
    onReady,
  } = {},
) {
  let activeXml = initialXml || buildBlankDrawioXml(showGrid);
  let baselineXml = activeXml;
  let initialized = false;
  let suppressNextAutosave = true;
  let reqSeq = 0;
  const pendingExports = new Map();

  const iframe = document.createElement("iframe");
  iframe.className = "drawio-frame";
  iframe.title = readonly ? "流程图只读预览画布" : "流程图编辑画布";
  iframe.setAttribute("referrerpolicy", "same-origin");
  iframe.src = buildDrawioEmbedUrl({ readonly });
  container.replaceChildren(iframe);

  let resolveReady;
  const readyPromise = new Promise((resolve) => {
    resolveReady = resolve;
  });

  function post(payload) {
    if (!iframe.contentWindow) return;
    iframe.contentWindow.postMessage(JSON.stringify(payload), window.location.origin);
  }

  function sendLoad(xmlToLoad) {
    activeXml = xmlToLoad || buildBlankDrawioXml(showGrid);
    baselineXml = activeXml;
    suppressNextAutosave = true;
    post({
      action: "load",
      xml: activeXml,
      autosave: readonly ? 0 : 1,
    });
    setTimeout(() => {
      suppressNextAutosave = false;
    }, 350);
  }

  function handleMessage(event) {
    if (event.source !== iframe.contentWindow || event.origin !== window.location.origin) {
      return;
    }
    if (typeof event.data !== "string" || !event.data.startsWith("{")) {
      return;
    }

    let msg;
    try {
      msg = JSON.parse(event.data);
    } catch {
      return;
    }

    if (msg.event === "configure") {
      post({ action: "configure", config: {} });
      return;
    }

    if (msg.event === "init") {
      initialized = true;
      sendLoad(activeXml);
      resolveReady();
      onReady?.();
      return;
    }

    if (msg.event === "load") {
      suppressNextAutosave = false;
      return;
    }

    if (msg.event === "autosave" && !readonly) {
      if (typeof msg.xml === "string" && msg.xml.length > 0) {
        activeXml = msg.xml;
        if (!suppressNextAutosave && activeXml !== baselineXml) {
          onDirtyChange?.(activeXml);
        }
      }
      return;
    }

    if (msg.event === "save" && !readonly) {
      if (typeof msg.xml === "string" && msg.xml.length > 0) {
        activeXml = msg.xml;
      }
      onSaveShortcut?.();
      return;
    }

    if (msg.event === "export") {
      const reqId = msg.message?.requestId;
      if (reqId && pendingExports.has(reqId)) {
        const entry = pendingExports.get(reqId);
        pendingExports.delete(reqId);
        clearTimeout(entry.timer);
        if (typeof msg.xml === "string" && msg.xml.length > 0) {
          activeXml = msg.xml;
        }
        entry.resolve({
          data: msg.data || "",
          xml: typeof msg.xml === "string" && msg.xml.length > 0 ? msg.xml : activeXml,
        });
      }
    }
  }

  window.addEventListener("message", handleMessage);

  async function exportFormat(format, options = {}) {
    const timeoutMs = options.timeoutMs ?? 15000;
    if (options.failFastIfNotReady && !initialized) {
      await Promise.race([
        readyPromise,
        new Promise((_, reject) =>
          setTimeout(() => reject(new Error("画布导出准备超时。")), timeoutMs),
        ),
      ]);
    } else {
      await readyPromise;
    }
    const requestId = `exp-${++reqSeq}-${Date.now()}`;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        pendingExports.delete(requestId);
        reject(new Error("导出超时，请稍后重试。"));
      }, timeoutMs);

      pendingExports.set(requestId, { resolve, reject, timer });
      post({
        action: "export",
        format,
        background: "#ffffff",
        border: options.border ?? 14,
        scale: options.scale ?? (format === "png" ? 2 : 1),
        requestId,
      });
    });
  }

  async function captureSaveSnapshot() {
    if (
      readonly ||
      (typeof activeXml === "string" && activeXml.length > maxSnapshotExportXmlLength)
    ) {
      return { xml: activeXml, thumbnail: null };
    }
    try {
      const exported = await exportFormat("svg", {
        border: 10,
        scale: 1,
        timeoutMs: saveSnapshotTimeoutMs,
        failFastIfNotReady: true,
      });
      const xml = exported.xml || activeXml;
      let thumbnail = null;
      if (
        typeof exported.data === "string" &&
        exported.data.startsWith("data:image/svg+xml") &&
        exported.data.length <= maxThumbnailBytes &&
        new TextEncoder().encode(exported.data).length <= maxThumbnailBytes
      ) {
        thumbnail = exported.data;
      }
      return { xml, thumbnail };
    } catch {
      return { xml: activeXml, thumbnail: null };
    }
  }

  function markSaved(savedXml) {
    if (typeof savedXml === "string" && savedXml.length > 0) {
      activeXml = savedXml;
    }
    baselineXml = activeXml;
  }

  async function reloadXml(nextXml, nextShowGrid = showGrid) {
    showGrid = nextShowGrid;
    await readyPromise;
    if (initialized) {
      sendLoad(nextXml || buildBlankDrawioXml(nextShowGrid));
    }
  }

  function destroy() {
    window.removeEventListener("message", handleMessage);
    for (const entry of pendingExports.values()) {
      clearTimeout(entry.timer);
      entry.reject(new Error("编辑器已卸载。"));
    }
    pendingExports.clear();
    iframe.remove();
  }

  return {
    ready: readyPromise,
    getCurrentXml: () => activeXml,
    exportFormat,
    captureSaveSnapshot,
    markSaved,
    reloadXml,
    destroy,
  };
}
