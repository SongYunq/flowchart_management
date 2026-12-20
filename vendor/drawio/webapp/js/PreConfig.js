/**
 * Copyright (c) 2006-2024, JGraph Holdings Ltd
 * Copyright (c) 2006-2024, draw.io AG
 *
 * Modified for Online Flowchart Management System (Apache-2.0 Section 4(b) Notice):
 * 1. Locked self-hosted editor into strict offline intranet mode (offline=1, stealth=1, lockdown=1, plugins=0).
 * 2. Disabled all external cloud storage providers, AI generation endpoints, and external export/icon services.
 * 3. Configured DRAWIO_CONFIG to prune File/Extras/Help menus, text-to-diagram/template/comment/collab-cursor/openLink menu items, and harmonize styling with the host workspace.
 */
window.DRAWIO_PUBLIC_BUILD = false;
window.EXPORT_URL = null;
window.PLANT_URL = null;
window.DRAWIO_BASE_URL = null;
window.DRAWIO_VIEWER_URL = null;
window.DRAWIO_LIGHTBOX_URL = null;
window.DRAW_MATH_URL = 'math4/es5';
window.ICONSEARCH_PATH = null;
window.ICON_SERVICE_PATH = null;

// Disable all third-party cloud storage OAuth / client identifiers
window.DRAWIO_GOOGLE_CLIENT_ID = null;
window.DRAWIO_GOOGLE_VIEWER_CLIENT_ID = null;
window.DRAWIO_DROPBOX_ID = null;
window.DRAWIO_ONEDRIVE_CLIENT_ID = null;
window.DRAWIO_GITHUB_ID = null;
window.DRAWIO_GITLAB_ID = null;
window.DRAWIO_TRELLO_CLIENT_KEY = null;
window.DRAWIO_MSGRAPH_CLIENT_ID = null;

// Force offline, stealth, plugin-free sandbox before Init.js evaluates urlParams
if (typeof urlParams === 'object' && urlParams !== null)
{
	urlParams['offline'] = '1';
	urlParams['stealth'] = '1';
	urlParams['lockdown'] = '1';
	urlParams['plugins'] = '0';
	urlParams['gapi'] = '0';
	urlParams['db'] = '0';
	urlParams['od'] = '0';
	urlParams['tr'] = '0';
	urlParams['gh'] = '0';
	urlParams['gl'] = '0';
	urlParams['ms365'] = '0';
	urlParams['picker'] = '0';
	urlParams['sync'] = 'none';
}

window.DRAWIO_CONFIG = {
	settingsName: 'flowchart-workspace',
	showSplashOnStart: false,
	suppressNewWindows: true,
	enableAi: false,
	enableChatGpt: false,
	enableCustomLibraries: false,
	compressXml: false,
	autosaveDelay: 250,
	hideMenus: ['file', 'extras', 'help'],
	hideMenuItems: [
		'insertTemplate',
		'mermaid',
		'generate',
		'insertAdvanced',
		'fromText',
		'plantUml',
		'formatSql',
		'csv',
		'comments',
		'showRemoteCursors',
		'shareCursor',
		'openLink'
	],
	enabledLibraries: ['general', 'flowchart', 'basic', 'arrows2', 'uml', 'bpmn', 'er', 'misc'],
	defaultLibraries: 'general;flowchart;basic;arrows2',
	css: [
		'body.geEditor { font-family: "Google Sans", "Inter", "PingFang SC", "Microsoft YaHei", -apple-system, sans-serif !important; }',
		'.geShareBtn, a[href*="draw.io"], a[href*="diagrams.net"], a[href*="github.com"] { display: none !important; }'
	].join('\n')
};
