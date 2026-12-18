// The face-animation interpreter FUN_00041d6c / FUN_00041da2, as the track introduction uses it.
//
// The screen owns eight slots.  A slot points at a face-animation stream (the static idle program
// or the lip-sync stream a kind-4 script record carries) and runs its commands whenever no timer is
// pending.  Commands are documented in docs/formats/track-intro.md; the timing reproduces 0x41da2's
// millisecond countdown with the overflow carried into the next wait ([0x41f0c]), and the blink
// interval uses the game's own 16-bit add-with-carry recurrence (0x2428d) from its shipped seed.
using System.Collections.Generic;

namespace Slipstream.Game
{
    public sealed class FaceAnimator
    {
        public const int SlotCount = 8;

        sealed class Slot
        {
            public bool Active;
            public byte[] Program;
            public int Ip;
            public ushort Timer;
            public ushort Elapsed;
            public int LoopCount;
            public readonly int[] Return = new int[5];
        }

        readonly Slot[] _slots = new Slot[SlotCount];
        readonly int[] _frames = new int[TrackIntro.LayerCount];
        readonly int[] _frameCounts = new int[TrackIntro.LayerCount];

        // 0x24254..0x24259: the three-word state the shipped image holds.
        ushort _r0 = 0x5A4A;
        ushort _r1 = 0x0248;
        ushort _r2 = 0xB753;

        /// <summary>The timer overshoot carried into the next wait (the word at 0x41f0c).</summary>
        ushort _overflow;

        static byte[] _idle;

        public FaceAnimator()
        {
            for (int i = 0; i < SlotCount; i++) _slots[i] = new Slot();
            for (int i = 0; i < TrackIntro.LayerCount; i++)
                _frameCounts[i] = TrackIntro.Layer(i, false).Frames;
        }

        /// <summary>The current frame of layer <paramref name="layer"/> (see <see cref="FaceLayer"/>).</summary>
        public int Frame(int layer) => layer >= 0 && layer < _frames.Length ? _frames[layer] : 0;

        public int FrameCount(int layer) =>
            layer >= 0 && layer < _frameCounts.Length ? _frameCounts[layer] : 0;

        public bool AnyActive
        {
            get
            {
                for (int i = 0; i < _slots.Length; i++) if (_slots[i].Active) return true;
                return false;
            }
        }

        public int ActiveSlots
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _slots.Length; i++) if (_slots[i].Active) count++;
                return count;
            }
        }

        /// <summary>Back to the screen's opening state: no frames set, no slots running.</summary>
        public void Reset()
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                _slots[i].Active = false;
                _slots[i].Program = null;
                _slots[i].Ip = 0;
                _slots[i].Timer = 0;
                _slots[i].Elapsed = 0;
                _slots[i].LoopCount = 0;
            }
            for (int i = 0; i < _frames.Length; i++) _frames[i] = 0;
            _overflow = 0;
            _r0 = 0x5A4A;
            _r1 = 0x0248;
            _r2 = 0xB753;
        }

        /// <summary>Starts the static idle pose and blink loop (0x41d6c(0x57a29) at 0x57553).</summary>
        public void SpawnIdle()
        {
            if (_idle == null) _idle = TrackIntro.IdleProgram();
            Spawn(_idle, 0);
        }

        /// <summary>
        /// 0x41d6c: takes the first inactive slot and starts <paramref name="program"/> at
        /// <paramref name="offset"/> with its loop counter 5, timer 0 and elapsed-time marker 0xffff.
        /// </summary>
        public bool Spawn(byte[] program, int offset)
        {
            if (program == null || offset < 0 || offset >= program.Length) return false;
            for (int i = 0; i < _slots.Length; i++)
            {
                var slot = _slots[i];
                if (slot.Active) continue;
                slot.Active = true;
                slot.Program = program;
                slot.Ip = offset;
                slot.Timer = 0;
                slot.Elapsed = 0xffff;
                slot.LoopCount = 5;
                for (int r = 0; r < slot.Return.Length; r++) slot.Return[r] = 0;
                return true;
            }
            return false;
        }

        /// <summary>0x41da2: one frame of the interpreter, with <paramref name="deltaMs"/> since the last.</summary>
        public void Update(int deltaMs)
        {
            ushort delta = unchecked((ushort)deltaMs);
            for (int i = 0; i < _slots.Length; i++)
            {
                var slot = _slots[i];
                if (!slot.Active) continue;
                UpdateSlot(slot, delta);
            }
        }

        void UpdateSlot(Slot slot, ushort delta)
        {
            if (slot.Elapsed == 0xffff) slot.Elapsed = 0;
            else slot.Elapsed = unchecked((ushort)(slot.Elapsed + delta));

            if (slot.Timer != 0)
            {
                slot.Timer = unchecked((ushort)(slot.Timer - delta));
                if (slot.Timer != 0)
                {
                    if ((short)slot.Timer > 0) return;   // still waiting
                    _overflow = unchecked((ushort)(-(short)slot.Timer));
                    slot.Timer = 0;
                }
            }

            Dispatch(slot);
        }

        void Dispatch(Slot slot)
        {
            var program = slot.Program;
            while (slot.Active)
            {
                if (slot.Ip < 0 || slot.Ip + 2 > program.Length)
                {
                    slot.Active = false;
                    return;
                }

                int op = U16(program, slot.Ip);
                slot.Ip += 2;
                switch (op)
                {
                    case 0: // wait an explicit number of milliseconds
                    {
                        if (slot.Ip + 2 > program.Length) { slot.Active = false; return; }
                        int delay = U16(program, slot.Ip);
                        slot.Ip += 2;
                        if (Wait(slot, delay)) continue;
                        return;
                    }
                    case 1: // jump
                    {
                        if (slot.Ip + 4 > program.Length) { slot.Active = false; return; }
                        slot.Ip = (int)U32(program, slot.Ip);
                        continue;
                    }
                    case 2: // loop: decrement the slot's counter and jump
                    {
                        if (slot.Ip + 4 > program.Length) { slot.Active = false; return; }
                        int loop = unchecked((ushort)(slot.LoopCount - 1));
                        slot.LoopCount = (short)loop < 0 ? -1 : (int)loop;
                        if ((short)loop < 0) { slot.Active = false; return; }
                        int target = (int)U32(program, slot.Ip);
                        slot.Ip += 4;
                        if (loop < slot.Return.Length) slot.Return[loop] = slot.Ip;
                        slot.Ip = target;
                        continue;
                    }
                    case 3: // start a second slot on the same stream
                    {
                        if (slot.Ip + 4 > program.Length) { slot.Active = false; return; }
                        int target = (int)U32(program, slot.Ip);
                        slot.Ip += 4;
                        Spawn(program, target);
                        continue;
                    }
                    case 4: // advance a layer's frame
                    {
                        if (slot.Ip + 4 > program.Length) { slot.Active = false; return; }
                        int layer = U16(program, slot.Ip);
                        int add = U16(program, slot.Ip + 2);
                        slot.Ip += 4;
                        if (layer < _frames.Length)
                            SetFrame(layer, unchecked((ushort)(_frames[layer] + add)));
                        continue;
                    }
                    case 5: // stop
                        slot.Active = false;
                        return;
                    case 6: // set a layer's frame
                    {
                        if (slot.Ip + 4 > program.Length) { slot.Active = false; return; }
                        int layer = U16(program, slot.Ip);
                        int frame = U16(program, slot.Ip + 2);
                        slot.Ip += 4;
                        if (layer < _frames.Length) SetFrame(layer, frame);
                        continue;
                    }
                    case 7: // wait a random time in [low, high)
                    {
                        if (slot.Ip + 4 > program.Length) { slot.Active = false; return; }
                        int low = U16(program, slot.Ip);
                        int high = U16(program, slot.Ip + 2);
                        slot.Ip += 4;
                        int range = unchecked((ushort)(high - low));
                        uint product = (uint)NextRandom() * (uint)range;
                        int delay = unchecked((ushort)(low + (int)(product >> 16)));
                        if (Wait(slot, delay)) continue;
                        return;
                    }
                    case 8: // wait until the slot's elapsed time is past the operand
                    {
                        if (slot.Ip + 2 > program.Length) { slot.Active = false; return; }
                        int at = U16(program, slot.Ip);
                        if (at >= slot.Elapsed)
                        {
                            slot.Ip -= 2;            // restart this command next frame (0x41eb8)
                            return;
                        }
                        slot.Ip += 2;
                        continue;
                    }
                    default:
                        slot.Active = false;
                        return;
                }
            }
        }

        /// <summary>0x41edf: subtract the carried overshoot; true when the command continues now.</summary>
        bool Wait(Slot slot, int delay)
        {
            short left = unchecked((short)((ushort)delay - _overflow));
            if (left <= 0)
            {
                _overflow = unchecked((ushort)left);
                return true;
            }
            slot.Timer = (ushort)left;
            return false;
        }

        void SetFrame(int layer, int frame) =>
            _frames[layer] = frame >= 0 && frame < _frameCounts[layer] ? frame : 0;

        /// <summary>0x2428d: the game's 16-bit add-with-carry state, returned in AX.</summary>
        ushort NextRandom()
        {
            ushort ax = _r0;
            ushort bx = _r1;
            _r0 = bx;
            ax = unchecked((ushort)(ax + bx));
            bx = _r2;
            _r1 = ax;
            ax = unchecked((ushort)(ax + bx));
            _r2 = ax;
            return ax;
        }

        static int U16(byte[] b, int o) => b[o] | (b[o + 1] << 8);

        static uint U32(byte[] b, int o) =>
            (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
    }
}
