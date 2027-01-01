# Reverse-Engineering Report — P709_MOUSE_V03_00_09

**Artifact:** `P709_MOUSE_V03_00_09.zip` → single file `P709_MOUSE_V03_00_09.bin`
**Product identified from firmware strings:** ASUS ROG Keris Wireless AimPoint (model **P709**)
**Analysis type:** Static reverse engineering only (no hardware, no execution, no decompiler).
Tools: Python 3 + Capstone 5.0.7 (Thumb/Thumb-2 disassembly), `zipfile`, `hashlib`.
No ELF/symbol/debug information, no bootloader header, no manifest — a raw flash dump.

---

## 1. Executive summary

This is **not** one firmware image. It is a **raw 1 MiB flash dump** (`0xFF000` bytes, i.e.
1023 KiB; the final 4 KiB page `0xFF000–0x100000` is absent from the file) of a
**Cortex-M4, Nordic nRF52-family SoC (almost certainly an nRF52840)** containing
**four separate ARM images** plus a shared configuration record:

| # | Flash range | Role (evidence-based) |
|---|-------------|------------------------|
| A | `0x00000–0x1BFFF` (112 KiB) | First-stage / vector-dispatch shim. Tiny (1 KiB stack), all IRQ handlers trampoline through a RAM table, validates a config pointer and jumps to a selected application. |
| B | `0x1C000–0x4EFFF` (204 KiB allocated; code to `0x398B1`) | **Main mouse application** — the real runtime firmware. USB CDC, 2.4 GHz / BLE radio, power management, sleep/wake, DTM, bootloader entry, `ROG KERIS WIRELESS AIMPOINT` USB strings. |
| Header | `0xD4000–0xD43FF` (1 KiB record) | Shared configuration / image descriptor record, byte-sum-checksummed, read and validated by both B and D. |
| C | `0xDB000–0xE6FFF` (48 KiB; code to `0xE4330`) | Secondary / DTM-target image. Nordic nRF5-SDK-style **USB CDC ACM** application (`app_usbd`, `cdc_acm`, `app_timer`, `GPIOTE`, `app_button`, `uart_log_backend`, …). Word-sum-checksummed and validated before jumping to it. |
| D | `0xF3000–0xFB8D1` (48 KiB allocated; code to `0xFB8D1`) | **“Gaming Mouse Bootloader”** — second-stage bootloader. Validates C, then jumps to an application / DTM image via `SVC #0x18`. |

The large `0xFF`-erased gaps (`0x4F000–0xD3FFF`, `0xE7000–0xF2FFF`) are unprogrammed
flash, not missing data. Integrity is protected only by **additive checksums**
(verified below) — no cryptographic signature or encryption was found in the
validation paths examined.

---

## 2. Artifact inventory and hashes

| Item | Value |
|---|---|
| ZIP size | 213,547 bytes |
| ZIP SHA-256 | `175278657f47173df2e6627823a6b3a84ec34f67617719fc8842a071a3574874` |
| `.bin` size | 1,044,480 bytes = `0xFF000` |
| `.bin` MD5 | `c8d674fccaaae6bcfa345dc51a423bf6` |
| `.bin` SHA-1 | `fb25cd1b2c91acc4cb993aba3868d43232daf096` |
| `.bin` SHA-256 | `9be1ae18dde01bdc7ad868c267e933a628834e88281fa8993113877c9b2dc122` |
| ZIP entry date | 2024-11-14 07:36:02 |
| File type | Raw binary flash image (no `.hex`, UF2, DFU, or ZIP-internal manifest) |

Per-region SHA-256 (for reference):

| Region | Range | SHA-256 (first 16 hex) |
|---|---|---|
| A | `0x00000–0x1C000` | `0e83e8e53896b785…` |
| B | `0x1C000–0x4F000` | `24ac2f38617067b0…` |
| Header | `0xD4000–0xDB000` | `cc6f54b5f1caca53…` |
| C | `0xDB000–0xE7000` | `0ee77f680508d5e1…` |
| D | `0xF3000–0xFF000` | `990f1cbe0b392355…` |

Code-only hashes (to first zero padding) were also computed during analysis
(B: `f056dc6a…`, C: `2bdebb32…`, D: `5ad66970…`) — see analysis notes.

---

## 3. Platform identification

### 3.1 CPU and memory map

* **ARM Cortex-M4, Thumb-2.** All four images start with a standard Cortex-M vector
  table (initial SP, then Reset / exception / IRQ entries). Disassembly shows
  32-bit Thumb-2 instructions (`mov.w`, `blx`, `ldrd`, `svc`, `ldrex/strex`, …)
  which a Cortex-M0/M0+ cannot execute.
* **Flash at `0x00000000`, RAM at `0x20000000`.** Vector-table SPs are in
  `0x20000000–0x2000A958`. Literal pools in B reference RAM up to `0x2003FFF4`,
  i.e. the full **256 KiB** RAM window of an nRF52840.
* **GPIO at `0x50000000` (P0) / `0x50001000` (P1)** — proven, not assumed:
  code at `0xDFB86` (C) and `0xF3D9E` (D) writes `0x10` to `+0x508` (OUTSET),
  `0x10000` to `+0x50C` (OUTCLR) and reads `+0x510` (IN); a helper returns
  `0x50000000` for pins `< 32` and `0x50001000` otherwise.
* A USB device peripheral is used throughout (USB power / ready / CDC strings,
  `app_usbd` / `cdc_acm` module names), ruling out nRF52832 (no USB, 512 KiB
  flash, 64 KiB RAM). Together with the 1 MiB flash size, **nRF52840** (or the
  closely related nRF52833 with a 1 MiB dump) is the only fit; nRF52840 is the
  standard part for this class of tri-mode mouse.
* **Vendor stack:** Nordic nRF5 SDK naming is pervasive in C (`app_timer.*`,
  `app_button`, `GPIOTE`, `atfifo`, `app_usbd_core`, `uart_log_backend`,
  `log_mempool`, `BSP event id`, `Backends flushed`, `warning`), and a lone
  `" nRF5x"` string at `0x7C13` in A. No other vendor’s SDK naming appears.

> Caveat: the firmware contains no explicit chip-ID / part-number string, so
> “nRF52840” is an inference from flash/RAM sizes, USB, dual GPIO ports and the
> nRF5 SDK — very strong, but not a quoted part number. Two hardware register
> blocks are used whose vendor names I do **not** assert with certainty:
> `0x10000000` (+`0x10`, `+0x14`, `+0x130`) and `0x40000000` (+`0x10C`, `+0x110`).
> Their behaviour is described functionally in §5.1/§6.1.

### 3.2 Product identification

* `"ROG KERIS WIRELESS AIMPOINT"` — B (`0x1E928`, `0x39476`), header (`0xD4040`),
  D header area. `"ROG KERIS W"` — B (`0x1F298`), header (`0xD4060`).
* `"ASUSTeK"` manufacturer string in B, C and D USB string tables; `"Default
  configuration"`, `"User 1"` serial in all three.
* `P709` itself appears **nowhere** in the binary — it is the ZIP/firmware
  filename (ASUS model code), not an embedded string. External ASUS listings
  confirm P709 = ROG Keris Wireless AimPoint (tri-mode, 36k/42k dpi AimPoint
  sensor, 75 g). No sensor-vendor string (PixArt/PAW), no “Bluetooth”, “dongle”
  or “Armoury” string exists in the firmware — the sensor is evidently driven
  purely by register/SPI traffic, not by named strings.

---

## 4. Flash map

```
0x00000  +-------------------+  A: first-stage shim            (112 KiB, fully programmed)
         |                   |
0x1C000  +-------------------+  B: main application            (code to 0x398B1, zero pad to 0x4EFFF)
         |                   |
0x4F000  +-------------------+  ERASED 0xFF                     (532 KiB)
         |                   |
0xD4000  +-------------------+  Header / config record         (1 KiB record + erased/zero pad to 0xDB000)
         |                   |
0xDB000  +-------------------+  C: USB CDC / DTM-target image  (code to 0xE4330)
         |                   |
0xE7000  +-------------------+  ERASED 0xFF                     (48 KiB)
         |                   |
0xF3000  +-------------------+  D: Gaming Mouse Bootloader      (code to 0xFB8D1, zero pad to 0xFF000)
         |                   |
0xFF000  +-------------------+  (file ends; final 4 KiB page absent)
```

Vector tables (all with Thumb-bit set on handler entries):

| Image | Base | Initial SP | Reset handler | Vector-table size | Non-zero entries |
|---|---|---|---|---|---|
| A | `0x00000` | `0x20000400` (1 KiB) | `0xA81` → entry `0x416` | `0x100` (64 entries) | 59 |
| B | `0x1C000` | `0x2000A958` | `0x1C4A9` → init `0x24C88` | `0x200` (128 entries) | 54 |
| C | `0xDB000` | `0x20006370` | `0xDB4DD` → init `0xDC004` | `0x200` (128 entries) | 54 |
| D | `0xF3000` | `0x20006A90` | `0xF34A5` → init `0xF466C` | `0x200` (128 entries) | 54 |

B, C and D share an identical startup idiom: `ldr r0,[pc,#0x18]; blx r0` then
`bx r0` to a second literal — i.e. call a common initialiser, then jump to
`main`. The initialiser (e.g. `0x24C88` in B, `0xDC004` in C, `0xF466C` in D)
reads a 64-bit value at `0x10000000+0x130`; if its high word is `8`, it writes
`0x40000000+0x10C`/`+0x110` and copies a small flash-resident configuration
table into RAM. B/C/D differ only in the table addresses — a shared vendor
startup, not three independent projects.

---

## 5. Image A — first-stage shim (`0x00000–0x1BFFF`)

* **Size / RAM:** 112 KiB of code; initial SP `0x20000400` — only 1 KiB of RAM
  is reserved, and all literal-pool RAM references stay in
  `0x20000000–0x20001048`. It is a deliberately tiny first stage.
* **IRQ dispatch:** unlike B/C/D, every IRQ handler is a 10-byte trampoline
  (e.g. at `0x714`):
  ```asm
  movs r0, #8            ; IRQ slot index (0x8, 0x10, 0x14, …)
  ldr  r1, [pc, #…]      ; → 0x20000000
  ldr  r1, [r1]          ; → *0x20000000 (RAM handler table pointer)
  ldr  r1, [r1, r0]      ; → handler for this IRQ
  bx   r1
  ```
  The real handlers are therefore registered in RAM by whichever application
  A jumps to. This is the classic “low-vector / shim” pattern, and it is why
  B/C/D all reserve `0x20000000–0x20002FFF` (their `.bss` starts at `0x20003000`).
* **Reset path:** `0xA80` loads literal `0x417` and `bx`es to entry `0x416`.
  Entry code repeatedly reads a pointer from address `0xFFC` (falling back to
  the register `0x10001000+0x18` when the word at `0xFFC` is erased,
  `0xFFFFFFFF`), validates a record with a checksum routine (`0x170`),
  requires a magic byte `0xAA`, and then calls the jump helper at `0xA84`:
  ```asm
  ; 0xA84: *0x20000000 = r0 (new vector base); SP = [r0]; bx [r0+4] (Reset)
  ```
  i.e. A relocates the vector table and jumps to the selected application.
* **Flash driver:** helpers at `0x13E`, `0x236`, `0x38E`, `0x562`, `0x5F4`, …
  use the two hardware values at `0x10000000+0x10` and `+0x14` (whose product
  is the total addressable flash size) for bounds checking, and erase/program
  flash in 4 KiB / 1 KiB units through routines that spin on status registers
  (`0x5A2`, `0x5C8`). `0x4F0` is a barrier (`dsb; …; dsb`) — a flash-write
  synchronisation routine.
* **Notable constant:** `0xCAFEBABE` appears 17 times in literal pools — a
  vendor magic / marker, not a user-visible string.
* **No user strings** except `" nRF5x"` at `0x7C13`. A contains no USB, radio,
  or mouse logic of its own.

---

## 6. Image B — main application (`0x1C000–0x398B1`)

This is the firmware that actually runs the mouse. Its `.rodata` (from
`0x1E900` onward) is the richest evidence in the dump:

* **Modes / transports:** `" enter CDC mode"`, `" leave CDC mode"`, `" CDC mode"`,
  `" RF_5s_DC"`, `"USB_Demo_Mode"`, `"USB_PM_Ct"`, `"USB_PM_Rs"`, `" PM_Rn"`,
  `"enter bootloader"`, `"enter DTM"`. Tri-mode operation (USB / 2.4 GHz /
  BLE-or-DTM) with a CDC (vendor / debug) mode and a USB power-management
  state machine.
* **Power:** `"Enter sleep"`, `" =Sleep_EXIT"`, `" Wake-up"`, `"@PM_nNRs"`,
  `"PM_nRs"`, `" idle resume"`, `"enter idle"`, `" =IdleCnt"`.
* **Fault handling:** `"=HardFault!!!"`.
* **Secure / EC config subsystem:** `" =ECCFG_FAIL"`, `"=ECCFG"`, `" =ECMD"`,
  `"SM_CG"`, `"SM_HP"`, `"Header is zero"`, `" =IdleCnt"`. Error strings imply
  a configuration-header validation stage; the exact expansion of “EC” is not
  recoverable from strings alone and is not asserted here.
* **DTM image handling:** `"=DTM_CKF"`, `"=DTM_CKP"`, `"Header is zero"` next
  to a checksum routine that validates the image at `0xDB000` (see §9).
* **USB identity:** manufacturer `"ASUSTeK"`, product
  `"ROG KERIS WIRELESS AIMPOINT"`, configuration `"Default configuration"`,
  serial `"User 1"`. No clean static 18-byte device descriptor was recoverable
  for B (the `12 01` byte sequences in B are code bytes, not a descriptor),
  so **no VID/PID is claimed for B**.
* **Peripherals:** GPIO (`0x50000000`/`0x50001000`), USB device (`0x40027000`
  — the register block most frequently referenced in B/C/D literal pools),
  timers/ RTC-class blocks (`0x40008000`, `0x40009000`, …), and the
  `0x10000000`/`0x40000000` blocks in the shared startup (§4).
* **End of code:** last non-zero byte at `0x398B1`; `0x398B2–0x4DFFB` is zero
  padding except for the image word-sum at `0x4DFFC` (see §9).

---

## 7. Header record (`0xD4000–0xD43FF`)

A 1 KiB record, present in otherwise-erased flash, read by **both** B
(`0x22878`) and D (`0xF3CE2`):

```
0xD4000: 05 01 67 1a 66 1a 00 aa 00 c0 01 00 6a 1a aa 00 …
         +0x20  "Gaming Mouse Bootloader"
         +0x40  "ROG KERIS WIRELESS AIMPOINT"
         +0x60  "ROG KERIS W"
         +0x80  "ROG KERIS WIRELESS AIMPOINT"
         +0x3FE  checksum halfword 0x5CF6
```

* Word at `+0x08` is `0x0001C000` — the base of Image B.
* `0xAA` marker bytes at `+0x07` and `+0x0E`. The halfwords `0x1A67` (`+0x02`),
  `0x1A66` (`+0x04`) and `0x1A6A` (`+0x0C`) look like USB product IDs rather than
  version counters: `0x1A66` is the ID of the mouse on a cable, and G-Helper lists
  `0x1A6A` for this mouse behind the Omni Receiver. The role of `0x1A67` is not
  known.
* **Checksum verified:** sum of bytes `0xD4000…0xD43FD` modulo `0x10000`
  equals the stored halfword `0x5CF6` at `0xD43FE`. Both B and D recompute
  exactly this sum (`uxth` after accumulating) and compare.

---

## 8. Image C — USB CDC / DTM-target image (`0xDB000–0xE4330`)

* **Identity:** USB device descriptor at `0xE3898`:
  USB 2.0, max packet 64, **VID `0x1915`, PID `0x520F`**, bcdDevice `0x0100`,
  manufacturer index 1, product index 2, serial index 3. String table:
  `"ASUSTeK"`, `"USB CDC"`, `"Default configuration"`, `"User 1"`.
  (VID `0x1915` is a test/non-ASUS VID — this image is clearly a generic
  Nordic-SDK-style utility, not the production mouse personality.)
* **Behaviour strings:** `"USBD CDC ACM example started."`, `"USB power
  detected"`, `"USB power removed"`, `"USB ready"`, `"Backends flushed"`,
  `"Bytes waiting: %d"`, `"RX: size: %lu char: %c"`, `"RTC: initialized."`,
  `" RTC instance already initialized."`.
* **Fault reporting:** a full hard-fault dump — `"HARD FAULT at 0x%08X"`,
  register dumps (`R0…R12`, `LR`, `PSR`), `"Stack violation: stack pointer
  outside stack area."`, `"MemManage Fault Address: 0x%08X"`, `"Bus Fault
  Address: 0x%08X"`, `"Fatal error"`, `"System reset"`, plus long
  `BusFault`/`MemManage` cause descriptions.
* **SDK modules (log-backend names):** `app_timer.*`, `GPIOTE`, `app_button`,
  `atfifo.m_req_fifo`, `atfifo.m_event_queue`, `app_usbd`, `cdc_acm`,
  `app_usbd_core`, `hardfault`, `cli_uart`, `pwr_mgmt`, `sortlist`,
  `uart_log_backend`, `balloc.log_mempool`, `log_mempool`.
* **Role:** a debug / factory / DTM-support application that B and D can
  validate and jump to. It is **not** the normal mouse runtime (its USB
  identity is generic “USB CDC”, not the Keris product name).

---

## 9. Image D — “Gaming Mouse Bootloader” (`0xF3000–0xFB8D1`)

* **Identity:** USB string table at `0xFB7B6`: `"ASUSTeK"`, product
  `"Gaming Mouse Bootloader"`, `"Default configuration"`, `"User 1"`.
  Log tags `"=Bootloader"`, `"enter bootloader"`.
* **Function:** validates the header record at `0xD4000` (§7), validates
  Image C at `0xDB000` by word-sum, then jumps. The jump at `0xF721E` builds
  a stack struct containing `0xDB000` and issues **`SVC #0x18`** — a
  supervisor-call jump-to-image mechanism (the same pattern A uses with its
  `0xA84` helper, but via SVC). Log strings `"Jump to DTM"` and
  `"Jump to Application"` bracket this path.
* **Error paths:** `"EC config Fail!!!"`, `"Header is zero"`, `" =ECCFG_FAIL"`.
* References to `0xD4000` (once), `0xDB000` (three times) and its own base
  `0xF3000` confirm D is the orchestrator between B and C.

---

## 10. Boot chain (inferred, with evidence)

```
Power-on reset → vector table at 0x00000 (Image A)
  → entry 0x416: validate config pointer / 0xAA record
  → jump helper 0xA84: relocate vector table, jump to selected image
       ├─→ Image B (main mouse app, 0x1C000)     [normal operation]
       └─→ Image D (bootloader, 0xF3000)         [update / recovery]
              → validate 0xD4000 header (byte-sum)
              → validate Image C (word-sum)
              → SVC #0x18 → jump to Image C (DTM) or back to B
  B itself can re-enter bootloader / DTM (“enter bootloader”, “enter DTM”)
  and validates C before using it (0x29912).
```

The exact condition that selects B vs. D in A is inside the config-pointer
validation at `0x416` and is not fully recoverable without the config record
that A reads at runtime (it is not present in this dump — the words at
`0xFF8`/`0xFFC` are erased `0xFF` in the file).

---

## 11. Integrity checks — verified

Two additive checksums, both **recomputed and confirmed** during analysis:

1. **Image word-sum (B and C).** Sum (modulo 2³²) of every 32-bit word from
   the image base through the word before the stored checksum equals the
   stored word:
   * B: words `0x1C000…0x4DFF8` → `0x842A15FC` at `0x4DFFC` ✔
   * C: words `0xDB000…0xE6FF8` → `0xFA291B05` at `0xE6FFC` ✔
   The D code at `0xF71A0` and B code at `0x29912` implement exactly this
   loop (count `0x2FFF` words for C) and compare against the stored word.
2. **Header byte-sum (0xD4000).** Sum of bytes `0…0x3FD` modulo `0x10000`
   equals `0x5CF6` at `+0x3FE` ✔ (implemented at B `0x22878`, D `0xF3CE2`).

**No cryptographic signature, hash, or encryption** was found in any of the
three validation paths examined. The firmware is a plain `.bin` — anyone with
flash access can patch an image and fix up the word-sum. That is normal for
consumer-mouse firmware of this class, but it means these checks are
integrity/corruption checks, **not** authenticity or anti-tamper measures.

---

## 12. Security and risk notes (static only)

* **No secrets found:** searches for `password`, `secret`, `AES`, `RC4`,
  `SHA`, `MD5`, `PixArt`, `PAW`, `Bluetooth`, `Armoury`, `P709` returned
  nothing (one coincidental `key` substring inside `"BSP button event key"`
  and one `BLE` byte sequence inside code). No embedded credentials or
  vendor keys are visible.
* **Debug/utility image present:** Image C is a full USB CDC ACM + CLI
  (`cli_uart`) + log-backend application. If it can be entered in the field
  (via bootloader/DTM paths), it is a powerful diagnostic surface. Whether
  entry is gated by a physical button, a host command, or is open, cannot
  be determined from the dump alone.
* **No signature verification** (§11). Firmware updates that only re-check
  word-sums are trivially forgeable by an attacker with flash/host access.
* **No obfuscation:** strings are plaintext, code is standard GCC output
  with `__aeabi_*` helpers, and the `0xCAFEBABE` / `0xAA` markers are
  obvious. The firmware is readily patchable by anyone with a flash tool.
* **No conclusion on radio security:** the 2.4 GHz / BLE pairing, encryption
  and key-exchange logic lives in B’s radio code, which was not decompiled
  to source; no finding is made here.

---

## 13. Limitations of this analysis

* Static disassembly only (Capstone linear sweep + targeted entry-point
  disassembly). No emulator, no Ghidra/IDA decompilation to C was available
  in this environment, and linear sweeps through interleaved data will
  mis-decode some bytes — all behavioural claims above are tied to
  hand-checked entry points, literal pools, or string references, not to
  bulk sweep statistics.
* No ELF, symbols, source, or build metadata exists in the artifact.
* The chip is identified as nRF52840 by inference (§3.1), not by a quoted
  part number; the `0x10000000` / `0x40000000` register blocks are described
  functionally, not by vendor register names.
* The runtime config record read by A (`0xFF8`/`0xFFC` indirection) and the
  contents of the erased gaps are absent from the dump.
* The sensor model, pairing protocol, and update protocol were not
  reverse-engineered to the point of naming them; only the mode/transport
  strings are reported.

---

## Appendix A — Key disassembly excerpts

**A: IRQ trampoline (`0x714`)**
```asm
movs r0, #8
ldr  r1, [pc, #0x23c]   ; → 0x20000000
ldr  r1, [r1]           ; handler table pointer
ldr  r1, [r1, r0]
bx   r1
```

**A: jump-to-application helper (`0xA84`)**
```asm
ldr  r2, [pc, #0x18]    ; → 0x20000000
str  r0, [r2]           ; *0x20000000 = new vector base
ldr  r1, [r0]           ; initial SP
mov  sp, r1
ldr  r0, [r0, #4]       ; Reset handler
bx   r0
```

**B/C/D shared initialiser (`0x24C88` in B)**
```asm
mov.w r2, #0x10000000
ldrd  r1, r0, [r2, #0x130]   ; 64-bit value
cmp   r1, #8
bne   …                       ; skip if not 8
… writes 0x40000000+0x10C/+0x110, copies flash config table to RAM …
```

**D: word-sum validation of C (`0xF71A0`)** — sums `0x17FF+1` words from
`0xDB000`, compares with the word at `0xE6FFC`, then `SVC #0x18` with a
stack struct containing `0xDB000`.

**Header validation (B `0x22878`, D `0xF3CE2`)** — accumulates bytes
`0…0x3FD` of the `0xD4000` record with `uxth`, compares with the halfword
at `+0x3FE` (`0x5CF6`).

## Appendix B — String index (selected)

| Address | String |
|---|---|
| `0x7C13` | ` nRF5x` (A) |
| `0x1E907` | ` enter CDC mode` (B) |
| `0x1E928` | ` ROG KERIS WIRELESS AIMPOINT` (B) |
| `0x1F7C3` | ` RF_5s_DC` (B) |
| `0x1F7D0` | `USB_Demo_Mode` (B) |
| `0x217D8` | `enter bootloader` (B) |
| `0x2180C` | `enter DTM` (B) |
| `0x3946A` | `ASUSTeK` / `ROG KERIS WIRELESS AIMPOINT` / `Default configuration` / `User 1` (B USB strings) |
| `0xD4020` | `Gaming Mouse Bootloader` (header) |
| `0xDBDA4` | `HARD FAULT at 0x%08X` (C) |
| `0xDF37C` | `USBD CDC ACM example started.` (C) |
| `0xE3898` | USB device descriptor, VID `0x1915` / PID `0x520F` (C) |
| `0xE3FA4` | `app_timer.m_check_uart_timer_id` … `log_mempool` (C module names) |
| `0xF3638` | `EC config Fail!!!` (D) |
| `0xF73DC` | `Jump to DTM` (D) |
| `0xF73F8` | `Jump to Application` (D) |
| `0xFB7B6` | `ASUSTeK` / `Gaming Mouse Bootloader` / `Default configuration` / `User 1` (D USB strings) |

*End of report.*
