; Z80Assembler regression test: TASM syntax. Assembled with --tasm (left-to-right expressions)
; and compared with tasm.bin. "; => xx" gives the bytes each line must produce.

#define DEFB .BYTE
#define DEFW .WORD
#define EQU  .EQU

            .ORG $0100
VAL         EQU 10
            DEFB VAL + 1 * 2            ; => 16
            .BYTE 2 + 3 * 4             ; => 14
            .BYTE 2 + (3 * 4)           ; => 0E
            .BYTE 10 - 2 - 3            ; => 05
            .BYTE $1AE0 + 1 % 256       ; => E1
            .BYTE 1 + 2 == 3            ; => FF
            .BYTE -2 + 5                ; => 03
            .BYTE HIGH $1234 + 1        ; => 13
            DEFW $1234                  ; => 34 12
            .TEXT "AB"                  ; => 41 42
            LD A,4 + 4 * 2              ; => 3E 10
            LD (IX+1+1*2),A             ; => DD 77 04
#ifdef DEFB
            .BYTE 1                     ; => 01
#else
            .BYTE 2
#endif
#ifndef NOT_DEFINED
            .BYTE 3                     ; => 03
#endif
#end
