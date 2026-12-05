/*
 * intr.c - the two 8259A interrupt controllers and the protected-mode vector table.
 *
 * Why: the program installs its own handlers (INT 31h 0205h) and then expects IRQ0 to
 * arrive - the DOS/4GW clock tick that drives whatever waits on it.  Until now the vectors
 * were not stored (0204h/0205h answered "not modelled"), the PIC did not exist and
 * host_poll() only counted, so nothing could ever fire.
 *
 * Modelled: the master (0x20/0x21) and slave (0xA0/0xA1) PICs' interrupt mask registers,
 * request and in-service registers, the EOI command (OCW2) and the vectors themselves.  A
 * delivered interrupt is a *call into the translated program* - the translation has no
 * single EIP to hand back, so delivery pushes the guest's frame (EFLAGS, CS, EIP) with the
 * last entered body address as the return address and calls the handler; when the handler's
 * IRET returns to us, the C call unwinds and the interrupted body continues.  The pushed
 * return address is therefore visible to a handler but never used for control flow - noted
 * where it is pushed in runtime32.c.
 *
 * Not modelled: priority rotation, polling mode, edge/level selection, the ICW programming
 * sequence beyond the mask register, and the real-mode vector table's own handlers.
 */
#include "recomp32.h"
#include "intr.h"
#include "dos32.h"

#include <stdio.h>
#include <string.h>

#include "state32.h"

static uint8_t g_imr[2] = { 0xff, 0xff };   /* all inputs masked after reset */
static uint8_t g_irr[2];                    /* requested, not yet acknowledged */
static uint8_t g_isr[2];                    /* acknowledged, awaiting EOI */
static int     g_logged[16];

void intr_init(void)
{
    g_imr[0] = g_imr[1] = 0xff;
    g_irr[0] = g_irr[1] = 0;
    g_isr[0] = g_isr[1] = 0;
}

void intr_raise(int irq)
{
    if (irq < 0 || irq > 15) return;
    if (irq > 7 && (g_imr[0] & 0x04)) return;       /* the slave arrives through IRQ2 */
    g_irr[irq > 7 ? 1 : 0] |= (uint8_t)(1u << (irq & 7));
}

/* The lowest unmasked request, acknowledged into the in-service register. */
int intr_ack(void)
{
    for (int irq = 0; irq < 16; irq++) {
        int c = irq > 7 ? 1 : 0;
        uint8_t bit = (uint8_t)(1u << (irq & 7));
        if (!(g_irr[c] & bit) || (g_imr[c] & bit)) continue;
        if (irq > 7 && (g_imr[0] & 0x04)) continue;
        g_irr[c] &= (uint8_t)~bit;
        g_isr[c] |= bit;
        return irq;
    }
    return -1;
}

int intr_in_service(int irq)
{
    int c = irq > 7 ? 1 : 0;
    return (g_isr[c] >> (irq & 7)) & 1;
}

void intr_eoi(int irq)
{
    int c = irq > 7 ? 1 : 0;
    g_isr[c] &= (uint8_t)~(1u << (irq & 7));
    if (irq > 7) g_isr[0] &= (uint8_t)~0x04u;       /* the cascade */
}

int intr_has_port(uint16_t port)
{
    return port == 0x20 || port == 0x21 || port == 0xa0 || port == 0xa1;
}

uint8_t intr_in(uint16_t port)
{
    switch (port) {
        case 0x21: return g_imr[0];
        case 0xa1: return g_imr[1];
        case 0x20:                              /* OCW3 read: IRR or ISR */
            return g_isr[0] ? g_isr[0] : g_irr[0];
        case 0xa0:
            return g_isr[1] ? g_isr[1] : g_irr[1];
        default:   return 0xff;
    }
}

void intr_out(uint16_t port, uint8_t value)
{
    switch (port) {
        case 0x21: g_imr[0] = value; break;
        case 0xa1: g_imr[1] = value; break;
        case 0x20:
            if (value == 0x20) g_isr[0] &= (uint8_t)~0x01u;    /* non-specific EOI */
            else if ((value & 0x60) == 0x60)                    /* specific EOI: L2..L0 */
                g_isr[0] &= (uint8_t)~(1u << (value & 7));
            break;
        case 0xa0:
            if (value == 0x20) g_isr[1] = 0;
            else if ((value & 0x60) == 0x60) g_isr[1] &= (uint8_t)~(1u << (value & 7));
            break;
        default:
            break;
    }
}

/* A trace line the first time an IRQ is delivered, so a run says which handlers exist. */
void intr_note_delivery(int irq, uint32_t handler)
{
    if (irq < 16 && !g_logged[irq]) {
        g_logged[irq] = 1;
        fprintf(stderr, "intr: IRQ%d delivered to 0x%08x\n", irq, handler);
    }
}

/* The PICs and the installed vectors at exit: whether anything could have fired at all. */
void intr_report(void)
{
    fprintf(stderr, "intr: imr=%02x/%02x irr=%02x/%02x isr=%02x/%02x\n",
            g_imr[0], g_imr[1], g_irr[0], g_irr[1], g_isr[0], g_isr[1]);
    for (int v = 0; v < 256; v++) {
        uint32_t h = dos32_vector((uint8_t)v);
        if (h) fprintf(stderr, "intr: vector %02xh -> 0x%08x\n", v, h);
    }
}

/* ---- state fixture ------------------------------------------------------------- */
struct intr_state { uint8_t imr[2], irr[2], isr[2]; };

size_t intr_state_size(void) { return sizeof(struct intr_state); }

void intr_state_save(void *p)
{
    struct intr_state *s = (struct intr_state *)p;
    memcpy(s->imr, g_imr, sizeof s->imr);
    memcpy(s->irr, g_irr, sizeof s->irr);
    memcpy(s->isr, g_isr, sizeof s->isr);
}

void intr_state_load(const void *p)
{
    const struct intr_state *s = (const struct intr_state *)p;
    memcpy(g_imr, s->imr, sizeof g_imr);
    memcpy(g_irr, s->irr, sizeof g_irr);
    memcpy(g_isr, s->isr, sizeof g_isr);
}