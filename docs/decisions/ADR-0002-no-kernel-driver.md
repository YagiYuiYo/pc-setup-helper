# ADR-0002: No kernel driver; detect-and-undo instead of hard blocking

**Status:** accepted (2026-12-07) · **Context:** fully preventing unwanted installs would need a file-system minifilter driver.

**Decision:** no kernel driver. Protection = folder locks (permissions), watching the places programs register themselves (Run keys, services, scheduled tasks, installed-program list, shell extensions, browser settings), snapshots with one-click undo, and switching on Microsoft Defender's own PUA protection. An elevated Windows service is added only in the universal edition, for actions that need administrator rights.

**Why:** a driver needs an EV certificate and Microsoft attestation, can crash the whole PC, and is a high-value attack target. Detect-and-undo covers the real cases seen so far (bundled add-ons installed into user folders).

**Consequences:** an installer running with administrator rights can still change things, but every change is caught, logged and reversible.
