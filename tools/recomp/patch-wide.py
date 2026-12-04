#!/usr/bin/env python3
"""
patch-wide.py - turn the generated PART2 translation unit into the port's build.

The playfield renderers use the original 320/80 constants baked into the translated
code.  This script rewrites those *specific* constants inside the few functions that
draw the scrolling playfield to the runtime globals from cpu16.h (g_pf_w, g_pf_row,
...), inserts the wide.c hooks into the level setup/loop, and writes a new
translation unit.  In 4:3 the globals are 320/80, so the generated code computes
exactly what the original bytes do.

It also inserts the other non-parity hooks that live in the middle of a generated
function - the shield, the debug level select and the sound-effect volume guard
(docs/enhancements.md #7..#9); every one of them is a no-op in a parity run.

Usage: patch-wide.py <recomp.c> <recomp_wide.c>
"""

import re
import sys

# constant -> replacement, per function address.  See docs/enhancements.md #5.
#   planar row advance      row_bytes - n
#   shadow row advance      width - n
#   clip / scroll / lead    width
#   tile table step         row_bytes
#   spawn horizon           width + 8
#   tube buffer segment     24 * width (384 rows of width bytes)
RULES = {
    '001950': [('0x50', '(g_pf_row)')],                       # row-offset table
    '002e1e': [('0x4f', '(g_pf_rm1)')],                       # tile -> VRAM planar
    # the row loop of the very same blitter is a separate "function" in the
    # disassembly (0x2e8b), because the body jumps into it: 0x2e1e handles the
    # eight-row group inline and jumps to 0x2e8c for any other row count.  Left
    # unpatched, the first and last partial tile-row group of every painted strip
    # advances 80 plane bytes per row while the rest of the picture advances 108,
    # which is a diagonal smear in the top/bottom rows of the playfield that
    # follows the horizontal scroll.  Same constant as 0x2e1e: one row less one.
    '002e8b': [('0x4f', '(g_pf_rm1)')],                       # tile -> VRAM planar, row loop
    '002ebd': [('0x13f', '(g_pf_wm1)')],                      # tile -> shadow
    '001d24': [('0x13f', '(g_pf_wm1)'),                       # tube copy
               ('0x1e00', '(g_pf_wrap)')],
    '0019c1': [('0x140', '(g_pf_w)')],                        # strip painter
    '001a7c': [('0x140', '(g_pf_w)')],                        # tube strip painter
    '005146': [('0x140', '(g_pf_w)')],                        # initial full-width draw
    '00512b': [('0x140', '(g_pf_w)')],                        # scroll S = y*W + x
    '005203': [('0x50', '(g_pf_row)'), ('0x140', '(g_pf_w)')],  # object clip
    '005184': [('0x140', '(g_pf_w)')],                        # scroll record clip
    '004d06': [('0x4a', '(g_pf_row - 6)'),                    # sprite shadow -> VRAM
               ('0x4c', '(g_pf_row - 4)'),
               ('0x4e', '(g_pf_row - 2)'),
               ('0x4f', '(g_pf_row - 1)'),
               ('0x128', '(g_pf_w - 24)'),
               ('0x130', '(g_pf_w - 16)'),
               ('0x138', '(g_pf_w - 8)'),
               ('0x280', '(8 * g_pf_row)'),
               ('0x500', '(16 * g_pf_row)'),
               ('0x780', '(24 * g_pf_row)'),
               ('0x13f', '(g_pf_wm1)'),
               ('0x9ff', '(8 * g_pf_w - 1)'),
               ('0x13ff', '(16 * g_pf_w - 1)'),
               ('0x1dff', '(24 * g_pf_w - 1)')],
    '004f1c': [('0x4e', '(g_pf_row - 2)'),                    # single sprite blit
               ('0x4f', '(g_pf_row - 1)'),
               ('0x138', '(g_pf_w - 8)'),
               ('0x280', '(8 * g_pf_row)'),
               ('0x140', '(g_pf_w)')],
    # These blitters rewind DI after drawing one VGA plane. The source sprite
    # pitches and source plane sizes are packed asset dimensions and stay fixed.
    '0033ee': [('0xf0', '(3 * g_pf_row)')],
    '003666': [('0x190', '(5 * g_pf_row)')],
    '003d99': [('0xa0', '(2 * g_pf_row)')],
    '003ed4': [('0x4ff', '(4 * g_pf_w - 1)')],                 # shadow sample rewind
    '0042ca': [('0x120', '(g_pf_w - 32)'),
               ('0x48', '(g_pf_row - 8)'),
               ('0x3c0', '(12 * g_pf_row)')],
    '0044d5': [('0x120', '(g_pf_w - 32)'),
               ('0x48', '(g_pf_row - 8)'),
               ('0xa00', '(32 * g_pf_row)')],
    '0046d6': [('0x120', '(g_pf_w - 32)'),
               ('0x48', '(g_pf_row - 8)'),
               ('0xf00', '(48 * g_pf_row)')],
    '0048d6': [('0x120', '(g_pf_w - 32)'),
               ('0x48', '(g_pf_row - 8)'),
               ('0x1900', '(80 * g_pf_row)')],
    '004a5a': [('0xb0', '(g_pf_w - 144)'),
               ('0x2c', '(g_pf_row - 36)'),
               ('0xe60', '(46 * g_pf_row)')],
    # the row painters walk the picture one 8-pixel tile column at a time: 39 full
    # tiles plus the two edge tiles make the original 320.  Those counts are the
    # picture width in tiles, so they have to follow it too - otherwise the
    # right-hand part of every row that scrolls in stays stale.
    '001b31': [('0x27', '(g_pf_w / 8 - 1)'),                  # row strip painter
               ('0x140', '(g_pf_w)')],
    '001bee': [('0x27', '(g_pf_w / 8 - 1)'),                  # tube row painter
               ('0x140', '(g_pf_w)')],
    # the tube row copy moves one whole shadow row as words: 0xa0 words = 320 bytes.
    # Left at 320 it only refreshes the original part of every row, so the wider
    # window keeps whatever the row held before - the wireframe smears and trails.
    '002de2': [('0xa0', '(g_pf_w / 2)')],                     # tube row copy
    # The attract demo's own sprite routines clip against a rectangle they store in
    # DG:0x6a52..0x6a58; the right edge is the picture width, so the objects the
    # wider view reveals have to be admitted there as well (the level's clippers
    # 0x5203/0x5184 do the same with their literal).
    '008b65': [('0x140', '(g_pf_w)')],                        # demo sprite clip (kind 1)
    '008fa9': [('0x140', '(g_pf_w)')],                        # demo sprite clip (kind 2)
}

# Every object routine starts with "screen x = x - camera x" and then drops the object
# when that screen x is outside the picture:  CMP AX,0x140 / JMP out.  That clip is the
# picture width, and it covers the object's *erase* as well as its draw, so leaving it
# at 320 in a 432-wide picture stops both at x = 320: an object that scrolls past x=320
# keeps its last pixels on screen for good, and every object that does so leaves
# another ghost - the "sprites smear, background is fine" picture.  The sub-clip
# (0x13c = 320-4, the right edge less one 4-pixel group) follows the same width.
# Found as "SUB AX,[DI+7]; CMP AX,0x140" in the disassembly.
SPRITE_CLIP_FUNCTIONS = [
    '00301b', '003157', '0032c7', '0033ee', '003533', '003666', '0037ad', '003952',
    '003afc', '003c6f', '003d99', '0040e0', '0042ca', '0044d5', '0046d6', '0048d6',
    '004a5a', '00500e',
]
SPRITE_CLIP_RULES = [('0x140', '(g_pf_w)'), ('0x13c', '(g_pf_w - 4)')]

# Every other screen blitter goes through the row table at 0x63ba.  The same
# constants there are the picture row stride (and multi-row corrections), so a
# function that touches the table gets this map applied as well.
GENERIC_TABLE_RULES = [
    ('0x4a', '(g_pf_row - 6)'),
    ('0x4c', '(g_pf_row - 4)'),
    ('0x4e', '(g_pf_row - 2)'),
    ('0x4f', '(g_pf_row - 1)'),
    ('0x50', '(g_pf_row)'),
    ('0x128', '(g_pf_w - 24)'),
    ('0x130', '(g_pf_w - 16)'),
    ('0x138', '(g_pf_w - 8)'),
    ('0x140', '(g_pf_w)'),
    ('0x13f', '(g_pf_wm1)'),
    ('0x280', '(8 * g_pf_row)'),
    ('0x500', '(16 * g_pf_row)'),
    ('0x780', '(24 * g_pf_row)'),
    ('0x9ff', '(8 * g_pf_w - 1)'),
    ('0x13ff', '(16 * g_pf_w - 1)'),
    ('0x1dff', '(24 * g_pf_w - 1)'),
    ('0x1e00', '(g_pf_wrap)'),
]


def block_lines(lines, addr):
    """Return [start, end] line indices of the fn_<addr> body."""
    st = None
    names = ['// FUN_0000_' + (addr.lstrip('0') or '0') + ' ',
             '// FUN_0000_' + addr.zfill(4) + ' ']
    for i, l in enumerate(lines):
        if any(l.startswith(n) for n in names):
            st = i
            break
    if st is None:
        raise SystemExit('function %s not found' % addr)
    j = st
    while j < len(lines) and 'fn_' not in lines[j]:
        j += 1
    depth = 0
    began = False
    for k in range(j, len(lines)):
        depth += lines[k].count('{') - lines[k].count('}')
        if '{' in lines[k]:
            began = True
        if began and depth == 0:
            return j, k
    raise SystemExit('unterminated function %s' % addr)


def replace_in_block(lines, start, end, const, repl):
    pat = re.compile(r'(?<![0-9A-Za-z_])' + re.escape(const) + r'(?![0-9A-Za-z_])')

    for i in range(start, end + 1):
        line = lines[i]

        def one(m, line=line):
            pre = line[max(0, m.start() - 5):m.start()]
            if pre.endswith('R8(') or pre.endswith('R16(') or pre.endswith('R32('):
                return m.group(0)
            return repl

        lines[i] = pat.sub(one, line)


def patch_instruction(lines, function, address, const, replacement):
    start, end = block_lines(lines, function)
    label = f'L_{address}:'
    for i in range(start, end + 1):
        if lines[i] == label:
            j = i + 1
            while j <= end and not lines[j].startswith(('L_', 'B_')):
                j += 1
            replace_in_block(lines, i + 1, j - 1, const, replacement)
            return
    raise SystemExit(f'instruction {address} missing in function {function}')


def insert_after(lines, function, anchor, *new_lines):
    start, end = block_lines(lines, function)
    for i in range(start, end + 1):
        if lines[i].strip() == anchor:
            lines[i + 1:i + 1] = new_lines
            return
    raise SystemExit(f'anchor {anchor!r} missing in function {function}')


def insert_before(lines, function, anchor, *new_lines):
    start, end = block_lines(lines, function)
    for i in range(start, end + 1):
        if lines[i].strip() == anchor:
            lines[i:i] = new_lines
            return
    raise SystemExit(f'anchor {anchor!r} missing in function {function}')


def main():
    if len(sys.argv) != 3:
        raise SystemExit('usage: patch-wide.py <recomp.c> <recomp_wide.c>')
    src_path, dst_path = sys.argv[1], sys.argv[2]
    lines = open(src_path, 'r', encoding='utf-8', errors='replace').read().split('\n')

    for addr, rules in RULES.items():
        start, end = block_lines(lines, addr)
        for const, repl in rules:
            replace_in_block(lines, start, end, const, repl)

    for addr in SPRITE_CLIP_FUNCTIONS:
        start, end = block_lines(lines, addr)
        for const, repl in SPRITE_CLIP_RULES:
            replace_in_block(lines, start, end, const, repl)

    # Every other function that indexes the row-offset table draws to the same
    # playfield; give it the runtime stride too.
    i = 0
    while i < len(lines):
        if not lines[i].startswith('// FUN_0000_'):
            i += 1
            continue
        j = i
        while j < len(lines) and 'fn_' not in lines[j]:
            j += 1
        depth = 0
        began = False
        end = j
        for k in range(j, len(lines)):
            depth += lines[k].count('{') - lines[k].count('}')
            if '{' in lines[k]:
                began = True
            if began and depth == 0:
                end = k
                break
        # The 32x80 blitter also uses 80 and its multiples for source
        # height and packed plane sizes. Patch its destination stride explicitly.
        if (not lines[i].startswith('// FUN_0000_48d6 ')
                and '0x63ba' in '\n'.join(lines[j:end + 1])):
            for const, repl in GENERIC_TABLE_RULES:
                replace_in_block(lines, j, end, const, repl)
        i = end + 1

    patch_instruction(lines, '48d6', '004a34', '0x50', '(g_pf_row)')

    # Gameplay uses the same visible width as the renderer.
    patch_instruction(lines, '60ba', '0063cb', '0x128', '(g_pf_w - 24)')
    patch_instruction(lines, '60ba', '00656f', '0x140', '(g_pf_w)')
    patch_instruction(lines, '6801', '006821', '0x138',
                      '(g_pf_w == 320 ? 312 : g_pf_w)')
    # This enemy spawner places an object at camera X plus the screen width.
    patch_instruction(lines, 'a952', '00a968', '0x140', '(g_pf_w)')

    # The generated ADD computes several flags from its operand. Sample the
    # spawn lead once so every part of that instruction uses the same value.
    insert_after(lines, '13e0', 'ENTRY(0x0013e0);', '  int spawn_lead;')
    patch_instruction(lines, '13e0', '0013fb', '0x148', 'spawn_lead')
    insert_after(lines, '13e0', 'L_0013fb:',
                 '  spawn_lead = wide_spawn_lead(R16(0x14));')

    # Enter widescreen before setup, then let the original initial draw fill the
    # entire width. Do not initialize the second planar page in wide mode: its
    # high rows wrap into the first page before the frame loop even starts.
    insert_after(lines, '1732', 'ENTRY(0x001732);', '  wide_level_begin();')
    # "Renew shield each level" (docs/enhancements.md #14).  Only 0x1528 calls 0x1732,
    # so this is the start of every level of a real game - and the player records (with
    # the shield points they ended the last level with) survive the level change.
    insert_after(lines, '1732', 'ENTRY(0x001732);', '  if (!g_entry) shield_level_begin();')
    # The level's HUD painter (0x13a5) is the port's "a level is on screen" signal: the
    # shield bars of the 16:9 picture are only drawn while it runs (docs/enhancements.md #8).
    insert_after(lines, '13a5', 'ENTRY(0x0013a5);', '  if (!g_entry) wide_hud_paint();')

    # The shield (docs/enhancements.md #8).  0x5f33 resets one player record (shield
    # flag +0x30 and points +0x31) and runs at the start of a game and again whenever a
    # player respawns, so the port arms the setting's points there - each life starts
    # with the chosen shield.  The hit handler 0x6a03 spends a point at 0x6a21 (DI is the
    # hit player there), and 0x65c1 draws the ship (SI is the player there): the port
    # arms the game's own invulnerability timer when a point is spent and hides the ship
    # and its flames on the blink phases.  The jump goes to the projectile loop, before
    # the two pushes, so the emulated stack stays balanced.
    insert_before(lines, '5f33', 'L_005f58:',
                  '  if (!g_entry) shield_player_init(R16(0x18));')
    # [Gameplay] Lives (docs/enhancements.md #15).  0x5e1e is the per-player setup of a
    # new game (only the new-game entry 0x146c calls it) and stores the original two
    # lives at 0x5e74 - only while 0x52b9 ("a game was won before") is 0.  The port
    # writes the setting's count on the way out, which also covers the path that skips
    # that store.  0x5f33 is where the record is reset after every death: with Unlimited
    # it is also where the count is topped up again.
    insert_before(lines, '5e1e', 'L_005e94:',
                  '  if (!g_entry) lives_player_init(R16(0x18));')
    insert_before(lines, '5f33', 'L_005f58:',
                  '  if (!g_entry) lives_after_reset(R16(0x18));')
    insert_after(lines, '6a03', 'L_006a24:', '  if (!g_entry) shield_hit(R16(0x1c));')
    insert_before(lines, '65c1', 'L_0065e8:',
                  '  if (!g_entry && shield_hide_ship(R16(0x18))) goto L_0066a0;')
    # 0x6283 counts the shield's message timer in +0x30 and flashes the "SHIELD" text and
    # the item name (0x65a3 -> 0x0987) at two points of every 89-frame cycle; that flash
    # also repaints the seven palette entries the ship is drawn with.  A shield the port
    # gives for a whole level would therefore repaint the ship non-stop, so the port
    # skips the block while its own shield is carried (never with Shield=None).
    insert_before(lines, '60ba', 'L_006289:',
                  '  if (!g_entry && shield_quiet(R16(0x18))) goto L_0062be;')
    # 0xf848 paints the GET READY / GAME OVER card - a static 320x200 picture drawn by
    # the same strip renderers.  It has to be drawn (and shown) 4:3, so the wide
    # geometry is dropped for it.
    insert_after(lines, 'f848', 'ENTRY(0x00f848);', '  if (!g_entry) wide_level_end();')
    # 0x8cac paints the WORLDS transition screen that starts the next world (after the
    # last level of the previous one).  It is another static 320x200 picture drawn by
    # the same strip renderers, and the level that just ended left the wide geometry
    # selected, so it has to go back to 4:3 here as well.  The world's first level
    # selects the wide geometry again at 0x1732.
    insert_after(lines, '8cac', 'ENTRY(0x008cac);',
                 '  if (!g_entry) wide_world_begin();')
    insert_after(lines, '5146', 'ENTRY(0x005146);',
                 '  if (!g_entry && wide_skip_page_init(R16(0x1c))) {',
                 '    R16(0x10) = (uint16_t)(R16(0x10) + 2);',
                 '    return;',
                 '  }')

    # The single-buffer fix goes at the end of every frame loop that swaps the
    # playfield record (0x138e inside 0x12a1, the level loop; 0x80c8/0x834f/0x8758/
    # 0x8f06/0xfb4f are the attract demo's loops).  The two 192-row playfield pages are
    # 384 rows apart, which at 432 pixels per row no longer fits in the 64 KB window
    # the guest can address, so the record has to stay on one page there too -
    # otherwise the second page wraps into the first and the demo shows the level's own
    # rows smeared across the picture.
    i = 0
    while i < len(lines):
        if not lines[i].startswith('// FUN_0000_'):
            i += 1
            continue
        j = i
        while j < len(lines) and 'fn_' not in lines[j]:
            j += 1
        depth = 0
        began = False
        end = j
        for k in range(j, len(lines)):
            depth += lines[k].count('{') - lines[k].count('}')
            if '{' in lines[k]:
                began = True
            if began and depth == 0:
                end = k
                break
        body = '\n'.join(lines[j:end + 1])
        if '0x1d8a' in body and '0xb4b' in body and 'wide_single_buffer_fix' not in body:
            for k in range(end, j, -1):
                if lines[k].strip() == 'return;':
                    lines.insert(k, '  wide_single_buffer_fix();')
                    end += 1
                    break
        i = end + 1

    for i, l in enumerate(lines):
        if l == '#include "recomp.h"':
            lines.insert(i + 1, '#include "wide.h"')
            lines.insert(i + 2, '#include "cheat.h"')
            lines.insert(i + 3, '#include "shield.h"')
            lines.insert(i + 4, '#include "lives.h"')
            lines.insert(i + 5, '#include "music.h"')
            break

    # The debug level select (docs/enhancements.md #7).  The front-end driver 0x1016
    # starts every played game with its world counter (CL) at 0 and the level driver
    # 0x1068 takes the map letter from AH; a function key in the main menu asks for
    # another world/map, and these two hooks apply it to the first level started after
    # the request.  The oracle runs the unpatched translation and cheat.c reports the
    # hook as unavailable there, so scripted oracle runs are unaffected.
    insert_before(lines, '1016', 'L_00102f:', '  cheat_level_loop();')
    # The driver zeroes AH right after storing AL into 0x103, so the map letter hook
    # goes after that (0x106e), where the value is pushed for the level start.
    insert_before(lines, '1068', 'L_00106e:', '  cheat_level_begin();')

    # Sound-effect volume (docs/enhancements.md #9).  0x04da scans the four event
    # streams of every track and queues the events that fall on the current song tick.
    # The level songs' sound-effect records leave the volume pointer at 0 (no volume
    # envelope).  The original bytes treat it as a song offset, so the effect slot's
    # volume is taken from the music's own first events and the effects go silent until
    # a later event happens to match; the final battle starts an effect before the first
    # music tick and is silent from the start.  Skip that substream when the pointer is
    # 0, so the slot keeps the effect's own level; 0xffff (0x0120's mute marker) is left
    # alone.  The snd_volume_stream_active() helper does nothing in a parity run, where
    # the guest stays byte-identical to the oracle.
    insert_after(lines, '04da', 'L_000518:',
                 '  if (!snd_volume_stream_active(R16(0x1c))) goto L_000532;')

    # The loud effect noise of world 7's arena (docs/enhancements.md #10).  fn_00f887
    # queues the effect in its ring (0xab1c) and then installs it on the single effect
    # slot with 0x0180; right after that the slot's volume byte decides how loud it
    # will be.  World 7 retriggers one effect every frame, so that effect owns the slot
    # and its ~5 Hz zap sits over the whole level; the port zeroes that byte while the
    # effect owns the slot and puts it back for the next effect.  Everything else - the
    # ring, the duration handling, the install itself - runs exactly as before.
    insert_after(lines, 'f887', 'fn_000180();',
                 '  snd_effect_volume((uint16_t)R16(0x4),'
                 ' (uint32_t)(R16(0x100)) * 16u + 0x20au);')

    # Every "play effect" request, accepted or refused by the driver's ring, is reported
    # to the synthesiser, which keeps an effect that the game re-triggers every frame on
    # a voice of its own (docs/enhancements.md #11).
    insert_after(lines, 'f887', 'ENTRY(0x00f887);',
                 '  opl_effect_request((uint16_t)R16(0x0) & 0xff, g_vtime);')



    # The effect slot is over when 0x06ad hands track 0 back to the music - song start
    # and every loop.  From then on channel 0 carries music again, and the synth must
    # not keep interrupted effects there (docs/enhancements.md #11).
    insert_after(lines, '06ad', 'ENTRY(0x0006ad);', '  snd_effect_slot_clear();')

    # The remastered soundtrack (docs/enhancements.md #12).  The guest's own AdLib
    # player stays the clock, but with [Sound] Music=Remaster the port plays the .OGG
    # of the same name instead and silences the OPL2 *music* notes (the effects stay):
    #   0x00ae  a song is set up (the caller loaded its .ZMP just before)
    #   0x0120  playback starts (0xf860's worker), with AX = the number of leading
    #           tracks it must mute (6 = the "fx only" sound mode: no music left)
    #   0x0471  the player's per-frame tick.  The title and END screens never call
    #           0xf860: 0xf9b0 (END) does 0x00ae + 0x0171 and 0xfab6 then runs 0x0471
    #           every frame, so the first tick after 0x00ae is what starts their song
    #           (0x0171 only turns the per-track duration handler off, it is not a stop)
    #   0x0445  every channel is silenced (end of a song, leaving a screen)
    # The loop point (0x06ad) is deliberately not an event: the remastered tracks are
    # longer than one loop of the tracker song and loop on their own.
    insert_after(lines, '00ae', 'ENTRY(0x0000ae);', '  music_song_begin();')
    insert_after(lines, '0120', 'ENTRY(0x000120);',
                 '  music_song_start((int)(R16(0x000) & 0xff));')
    insert_after(lines, '0471', 'ENTRY(0x000471);', '  music_song_tick();')
    insert_after(lines, '0445', 'ENTRY(0x000445);', '  music_song_stop();')

    open(dst_path, 'w', encoding='utf-8', newline='\n').write('\n'.join(lines))
    print('wrote %s' % dst_path)


if __name__ == '__main__':
    main()
