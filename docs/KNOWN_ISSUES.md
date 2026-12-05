# Known Issues and Limitations

## Open

- **Visual verification in automation.** The development shell has no interactive desktop, so screenshots of the
  running application cannot be captured there (WPF rendering and screen capture both fail with "handle is invalid").
  UI behavior is verified through UI Automation instead (tree, list, Inspector content, accessible names). Visual
  review of themes, spacing and high-DPI rendering must be done on an interactive desktop.
- **Large keys.** Expanding a key lists subkey names and then queries each child once to decide whether it shows
  an expander. For keys with tens of thousands of children (for example `HKCR\CLSID`) this takes noticeably longer
  than listing names alone; the UI stays responsive because the work runs on the thread pool.
- **Tree expander buttons** are exposed to UI Automation without a name; screen readers use the tree item's
  Expand/Collapse pattern instead.
- **Favorites** support folders in the data model, but the Favorites menu does not yet offer folder management.

## Resolved

- Value list rows were announced by their type name to screen readers; rows now expose the value name.
- Navigation notices ("Key not found", "cannot be listed") were overwritten by the asynchronous key load.
