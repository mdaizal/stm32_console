# STM32 terminal: design

**Intent.** Plug in an STM32 over the ST-Link's USB serial port and see whatever it
sends, without knowing the firmware's format first. For watching and debugging your own boards.

**Goals**
- Pick from detected ports, ST-Link marked. Default 115200 8N1. Reconnect after unplug.
- Auto / Text / Hex view. Switching re-renders what was already received. Bytes that are
  not readable are shown as symbols or hex, never silently removed.
- Suggest a speed by trying common baud rates (works only when the board sends text).
- Send text or hex. Log exact raw bytes plus a timestamped readable copy.
- Demo mode that needs no board.

**Non-goals.** Graphs, flashing, reading chip memory, SWO, RTT.

**Anti-goals.** Board output must never be able to corrupt the terminal; the app must not
crash when the cable is pulled.

**Approaches**
1. *C#/.NET, small own renderer (picked).* The user knows C#; one dependency (System.IO.Ports).
2. *C# with Terminal.Gui.* Ready-made widgets, but a large dependency for one scrolling pane.
3. *Python with Textual.* Quick to write, but not the user's stack.

The user approved C#/.NET. The own renderer is the builder's call.

**Limits.** Baud rate must match the firmware. Scrollback is bounded (4 MB); the log is not.
Not tested on physical hardware by the builder.
