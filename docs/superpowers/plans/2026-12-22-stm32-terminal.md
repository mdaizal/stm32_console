# STM32 Terminal Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A terminal app that shows any serial output from an STM32.

**Architecture:** A background thread owns the serial port and posts timestamped events to a
channel. The single-threaded UI loop feeds events to a `LineAssembler`, which turns bytes into
text or hex lines, and draws a frame built by a pure function. Raw events are kept so that a
view change can replay them.

**Tech Stack:** .NET 10, System.IO.Ports, xUnit.

**Spec:** docs/superpowers/specs/2026-12-22-stm32-terminal-design.md

## Global Constraints
- Default 115200 8N1; hex rows are 16 bytes and fit in 80 columns with a timestamp.
- No control byte from the board reaches the user's terminal unescaped.
- Burst gap 50 ms; scrollback 4 MB.

## Review Focus
- Escape sequences in board output: shown as symbols (Task 1).
- UTF-8 character or CRLF split across two reads: one intact line (Task 1).
- One bad byte in a text line: stays text, byte shown as `<B0>` (Task 1).
- Cable pulled mid-read: notice and retry, no crash (Task 2).
- Log folder not writable: notice, capture continues (Task 3).

### Task 1: Bytes to lines
Files: `src/Stm32Term/{Models,ByteText,LineAssembler,HexInput}.cs`, tests of the same names.
Produces: `LineAssembler(ViewMode)`, `.Feed(LinkEvent)`, `.Tick(DateTime)`, `.Preview`, `.Lines` callback;
`ByteText.Text/Hex/Width/Wrap/Readability`; `HexInput.TryParse`.
- [ ] Tests: text, binary, mixed, split chunks, idle gap, bare CR, 256-byte cap, every byte accounted for
- [ ] Implement, tests pass, commit

### Task 2: Link
Files: `src/Stm32Term/{Links,SerialLink,DemoLink,UartSim,LinkWorker,PortFinder,BaudProbe}.cs`, tests.
Produces: `ILink {Open, Read, Write, SetBaud, Dispose}`, `LinkWorker.Events`, `.Send`, `.SetBaud`, `.Probe`.
- [ ] Tests: probe picks the true rate from simulated UART waveforms; reconnect after read failure; port identification
- [ ] Implement, tests pass, commit

### Task 3: Logging and screen
Files: `src/Stm32Term/{CaptureLog,Session,Screen,TerminalWriter,App,Options,Program}.cs`, tests.
- [ ] Tests: raw log identical to input, unwritable folder, frame size at several terminal sizes, option parsing
- [ ] Implement, tests pass, commit

### Task 4: Real run
- [ ] Demo mode in tmux: views, send, log, speed detection, resize, quit restores the terminal
- [ ] Real `SerialPort` against a pseudo-terminal, including disconnect and reconnect
- [ ] README, commit
