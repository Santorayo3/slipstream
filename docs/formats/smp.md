# `.SMP` - the sound samples

980 entries, 2 439..379 315 bytes each (44 639 506 bytes in all).  An entry is **raw 8-bit
unsigned mono PCM**: byte 0 is the first sample and the last byte is the last sample, with no
header, no length word, no loop point and no compression.  Silence is `0x80`.

That is a small format; what makes it worth a page is that it was *not* assumed.  The catalogue
said "raw 8-bit data starting at 0x80, no obvious header", the rate unknown and the loop points
"from the driver".  All three questions are answered below from the running program.

## Byte map

```
+0x00  u8 pcm[]        the whole entry: one unsigned sample per byte, 0x80 = silence
```

Nothing else.  The entry's size is the sample's size.

Measured over the archive (`SLIPSTRM.RES` and `SLIPCD.RES` hold the same 980 entries):

| | value |
|---|---|
| entries | 980 (2 439 .. 379 315 bytes; 44 639 506 in all) |
| distinct sizes | 948 - no stride, no padding, no block alignment |
| odd lengths | 296 - a header or a word-aligned body cannot explain these |
| mean of the bytes | 115.6 .. 136.8 on every entry |

The mean is the sign convention: every entry is centred on 128 (`0x80`), which is what an
*unsigned* 8-bit stream looks like.  A signed stream's byte values average near 0 (or near 255
after the sign bit), never near 128, and the driver's own idle block - 1024 bytes that play
silence - is `0x80` throughout (`docs/../tools/README.md`, "the idle block" below).

## Where the bytes go: the driver, measured

The game does not compute with the entry directly; it hands it to the SOS driver module in
`HMIDRV.386` (`SoundCard=0xE015` -> "HMI DMA Driver For SB16 8 Mono", 0x6F2 bytes at linear
`0x800000`).  Two pieces of that module define the format:

**The play service** (`0x800403`, service 4 of the dispatcher table at `DS:0x100`):

```
EDI = linear address of the PCM block        ECX = byte length
page   = EDI >> 16                           address = EDI & 0xFFFF
count  = ECX - 1                             (the 8237 counts the last byte, not the size)
out 0x0B = 0x50 | channel | flags            (mode: write, single, auto-init)
out page-register, AL = page
out 0x0C = 0                              (clear flip-flop)
out address-port, low then high            (16-bit address)
out 0x0C = 0
out count-port, low then high
out 0x0A = channel                         (unmask)
out 0x22C = 0xC4, 0x00, count-lo, count-hi (8-bit auto-init DMA, unsigned mono)
```

There is **no rate parameter**: the service takes a pointer and a length, and the card reads
exactly those bytes.  A transfer is therefore the sample data itself, not a processed copy.

**The rate** (service 2, `0x800399`):

```
AX = rate ; out 0x22C = 0x41 ; out high byte of AX ; out low byte of AX
```

Measured in the reference harness (`SLIP_TRACE_SB16=1`), the whole dialogue is:

```
sb16: out 226 <- 01                reset
sb16: out 226 <- 00
sb16: in  22e -> ff                status
sb16: in  22a -> aa                reset acknowledgement
sb16: out 224 <- 83 / 225 <- 0b    mixer (input source/rate select)
sb16: out 22c <- 41 / 2b / 11      set output rate: (0x2B << 8) | 0x11 = 11025 Hz
sb16: out 22c <- c4 / 00 / ff / 03 8-bit auto-init DMA, 1 + 0x03FF = 1024 bytes
```

`0x2B11` is not a time constant: on the SB16 the `0x41` command takes the sample rate itself
(the card computes its own divider; DOSBox's `soundblaster.cpp` does the same
`dsp_change_rate((data[0] << 8) | data[1])`), and the value is the game's own field.  The game
writes it once, at linear `0x10B37`: `MOV dword [0x79610], 0x2B11` (the bytes
`C7 05 10 96 07 00 11 2B 00 00`), and both the mixer (`pc 0x5F680`) and the driver read `0x79610`
back (a `GUEST_WATCH_READ=79610:4` logs the read of `0x00002b11` in both).  So the mixer, the
card and the samples all run at **11 025 Hz**.

### The plumbed block, measured

With the DMA capture on (`SLIP_DMA_CAPTURE`), every transfer the card starts is logged with the
address and length it was given.  In a front-end or attract race the driver is fed one 1024-byte
block at `0x1000`; that block is all `0x80` (silence), the game re-arms nothing, and the card's
auto-init repeats it - the run shows the same block replayed every 92 879 polls, which is
`1024 / 11025 s` of guest time to the poll:

```
block 0 poll 3910    addr 00001000 len 1024 rate 11025 auto 1 channel 1
block 1 poll 96789   addr 00001000 len 1024 rate 11025 auto 1 channel 1
...
```

That block is the game's mixing buffer, not a `.SMP` entry: the mixer writes it byte by byte
(`GUEST_WATCH=1000:400` names `pc=0x5F9B2` writing `0x80`), and when a voice is active it mixes
the voice's bytes into it.  So the game's mixer is the consumer of the decoded sample, and the
card only ever sees mixed output.

## What is proved

**The decode is the entry, and the game holds exactly that.**  An attract race (`SLIP_PRESS=
400000:1c:100000,600000:39:100000,800000:1c:100000`, 50 M polls) loads the samples into the
Watcom heap; a `--dump-mem 800000:800000` of guest RAM then contains them:

```
BLASTER.SMP   9445 bytes at linear 0x9748b4    byte-identical, 9445 of 9445
MINEDROP.SMP  8500 bytes at linear 0x9844e0    byte-identical, 8500 of 8500
```

(the 16 bytes after each copy are heap allocator pointers - the copy ends exactly at the entry's
length, so nothing is added or dropped).  `SoundSampleTests.TheGameOwnCopyIsTheDecodedEntry`
redoes this comparison from the dump: it locates a distinctive 32-byte window of the entry and
then compares the *whole* entry from that offset, so a match inside another sample's leading
silence cannot pass.

**The card is given the buffer, not a processed copy.**  The play service's own bytes
(`0x800403`..`0x8004E9`, above) are the argument: EDI becomes the DMA address and ECX-1 the
count, and the DSP command carries that count.  The measured run confirms the plumbing on the
block the driver *is* given: 1024 bytes requested -> `count 0x03FF` on the 8237 and `C4 00 FF 03`
on the DSP.

**The rate is 11 025 Hz** - the game's own value, handed to the card once with `0x41` and used by
the mixer; no other rate is ever programmed.

## Reader

`SoundSample.Parse(byte[], label)` in `Slipstream.Content` (engine-free): the entry's bytes as
`Pcm`, with `Length`, `Duration` (at `GameSampleRate` = 11 025) and `ToFloatSamples()` for Unity's
`-1..1` range.  A rejection is named: fewer than 16 bytes is `TooShort` (the shortest shipped
entry is 2 439).

`tools/contenttests/SoundSampleTests.cs` pins the archive's arithmetic (980 entries, 2 439 ..
379 315 bytes, 44 639 506 in all, every mean in 100..155), pins the SHA-256 of four decodes, and
carries the guest-RAM comparison above.  The Unity side bakes each entry as an `AudioClip`
(`ContentBaker.BakeSounds`) and rebuilds it in the player through `SoundHydrator`
(`docs/asset-pipeline.md`).

## What is not in the file

* **no loop points**: the engine loops are the game's business (a voice's start/length are set
  per play, and `LOW`/`HIGH`/`PITSLP`/`CROWDLP` in the name table are the looping ones);
* **no per-sample rate**: every voice is mixed at the card's 11 025 Hz; a voice's *pitch* is the
  mixer's step, a runtime property, not a field;
* **no name**: the archive's directory carries it (`REFINERY`, `MINEDROP`, ...), see
  [res-container.md](./res-container.md).

## Reproducing the dumps

Run from `build32` with `SLIP_RES=..\res\game`:

```powershell
# the game's own copies in the heap (the state proof above); needs a race, not just the front end
$env:SLIP_PRESS='400000:1c:100000,600000:39:100000,800000:1c:100000'
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 50000000 --dump-mem 800000:800000:smp-proof\heap.bin

# the card's dialogue and the block it is given
$env:SLIP_TRACE_SB16='1'; $env:SLIP_TRACE_DMA='1'
.\slipstrm32.exe ..\re\import\slipstrm.img --polls 5000000
# the blocks themselves (start of each transfer) and their log
$env:SLIP_DMA_CAPTURE='dma\cap'; .\slipstrm32.exe ..\re\import\slipstrm.img --polls 5000000
```

`SoundSampleTests` looks for `build32/smp-proof/heap.bin` (or `SLIP_SMP_HEAP`) and skips that one
check loudly when it is absent; the archive checks always run.
