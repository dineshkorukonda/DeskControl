# DeskSpaces and DeskStyle implementation plan

**Goal** — Switch ordinary application windows per monitor while leaving the shell, native desktops and existing device controls intact.

1. Prove reversible minimization on disposable Win32 windows across two displays. Compare placement and maximized state. Avoid hiding, cloaking and off-screen parking because a crash can make those windows inaccessible.
2. Isolate a per-display state model and Windows adapter. Test movement, focus, pinning, closing, reordering and crash recovery. Persist only restorable identities before minimizing.
3. Add cursor-targeted commands, configurable shortcuts, rules, overview, dock handling and a non-activating indicator. Keep native desktop shortcuts untouched.
4. Probe Explorer composition support and expose only effects that can be applied and reversed on this build. Keep each module opt-in.
5. Review and test with disposable windows and the existing device suite. Package, install, verify and publish with limitations.
