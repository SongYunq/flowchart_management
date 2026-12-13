/**
 * Copyright (c) 2006-2024, JGraph Holdings Ltd
 * Copyright (c) 2006-2024, draw.io AG
 *
 * Modified for Online Flowchart Management System (Apache-2.0 Section 4(b) Notice):
 * Blocked outbound external window navigation and ensured irrelevant menus remain hidden.
 */
window.ICONSEARCH_PATH = null;
window.ICON_SERVICE_PATH = null;

if (typeof Menus !== 'undefined' && Menus.prototype)
{
	Menus.prototype.defaultMenuItems = ['edit', 'view', 'arrange'];
}

if (typeof EditorUi !== 'undefined' && EditorUi.prototype)
{
	// Prevent user from being guided outside the self-hosted intranet system (Acceptance 8.1.3)
	EditorUi.prototype.openLink = function() {};
}
