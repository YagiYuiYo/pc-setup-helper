# ADR-0001: One tray app built from modules

**Status:** accepted (2026-12-07) · **Context:** three separate helpers ran as separate processes, each with its own tray icon, hooks and startup entry; hotkeys collided.

**Decision:** one process and one tray icon. Every feature is a class derived from `ModuleBase` (id, title, summary, on/off, page, status). The core owns a single low-level keyboard hook, a single mouse hook, global-hotkey registration, settings and log; modules subscribe instead of installing their own.

**Consequences:** + one place to see and switch everything; + hotkeys can be checked centrally; + new features = one file. − a crash in one module affects all → every module call is wrapped and logged; hooks re-armed every 5 minutes.
