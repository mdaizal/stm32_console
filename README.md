# stm32term

A terminal app that shows whatever an STM32 sends over a serial port: text, binary or a mix.
You do not need to know the firmware's output format first.

```
 COM5  115200 8N1  ● connected  Auto view  RX 12,480 B  ● LOG
────────────────────────────────────────────────────────────────
12:04:31.102 Temp=24.6°C Hum=51
12:04:31.350 AA 55 01 0C FF 3E                               |.U...>|
12:04:31.602 ADC ready
────────────────────────────────────────────────────────────────
 text+CR LF> _
```

## Run

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). Works without a board first:

```bash
dotnet run --project src/Stm32Term -- --demo
```

With a board connected through the ST-Link's USB cable:

```bash
dotnet run --project src/Stm32Term
```

If one ST-Link is plugged in, the app connects to it. Otherwise it asks for a port.
`--help` lists the options, for example `COM5 --baud 9600 --format 8E1 --log captures`.

To make a single program file for Windows (use `linux-x64` or `osx-arm64` for others):

```bash
dotnet publish src/Stm32Term -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
```

## Keys

| Key | Does |
|---|---|
| F2 | Choose a port |
| F3 | Choose or type a speed, or let the app find it |
| F4 | View: Auto, Text, Hex. Data already received is shown again in the new view |
| F5, PgUp, PgDn, arrows, Home, End | Pause and scroll. Capture continues while paused |
| F6 | Start or stop logging |
| F7 | Line ending added to sent text: CR LF, LF, CR, none |
| F8 | Local echo: show or hide the data you send. Logs always record it |
| Tab | Send as text or as hex (`AA 55 0D`) |
| Ctrl+L | Clear |
| F10, Ctrl+C | Quit |

## How bytes are shown

- Readable lines are text. Other data is hex with its printable characters beside it.
- Control characters appear as symbols (`␛`) and undecodable bytes as `<B0>`, so the board can
  never disturb your terminal. A line's own line ending is not drawn in Text and Auto view.
- Auto is a judgement: a short binary frame made only of printable bytes looks like text.
  Hex view always shows the exact bytes.
- The screen keeps the last 4 MB or 50,000 lines. A log has no limit.

A log is two files: `capture-….bin` with the exact received bytes and `capture-….log` with timestamps.

## Nothing useful on screen?

- **Garbage:** the speed is wrong. Press F3 and choose "Find it for me". This needs a board that sends text.
- **Slightly wrong characters:** check parity. In STM32CubeMX, "8 bits (including parity)" with even
  parity is `--format 7E1`, and "9 bits (including parity)" is `--format 8E1`.
- **Silence:** the ST-Link's port is wired to one particular UART, on many Nucleo-64 boards USART2.
  Check your board's manual, and that the firmware prints to that UART.
- **Everything you type appears twice:** the green `<<` line is this app, the other is your firmware
  sending it back. Press F8 or start with `--no-echo` to hide the first.
- **Access denied:** close other serial programs, such as the one in STM32CubeIDE. On Linux, add yourself to
  the `dialout` group and sign in again.

Output through SWO or RTT does not use a serial port, so this app cannot show it.

## Tests

```bash
dotnet test
```
