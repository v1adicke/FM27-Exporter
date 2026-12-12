# Changelog

## 1.1.0

- Fixed: column headings in reverse order, over the wrong columns, on game version 27.2 (#3)
- Faster export: rows are read by their position in the list instead of one screen at a time.
  `FastExport = false` in the config brings back the 1.0 method
- New options: `RowsPerStep` (more rows per scroll step) and `Profile` (timing breakdown in the log)
- The log and the diagnostics file show where the headings are on screen

## 1.0.0

Initial release.

- Export any list to HTML, RTF and CSV (F8)
- Export selected players only
- Add all attribute columns to a view (Ctrl+F8)
- Diagnostics file (Shift+F8)
