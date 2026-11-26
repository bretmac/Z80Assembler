; ============================================================================
; Z80Assembler regression test program
; ============================================================================
; Assembled by Run-Tests.ps1 and compared byte for byte with test.bin.
;
; A comment of the form  "; => xx xx ..."  states the bytes a line must produce.
; On a line that expands into others (a macro call, INCLUDE, or the ENDR/ENDM that
; closes a REPT/IRP block) it covers every byte the expansion produces.
; Run-Tests.ps1 checks each of these against the listing, so test.bin is checked
; against hand-written expectations rather than only against itself.
; ============================================================================

* An asterisk in column 0 is also a comment line.

            INCLUDE "inc/defs.inc"
            ORG $8000

start:

; ============================================================================
; 1. Every instruction encoding
; ============================================================================
            INCLUDE "opcodes.inc"

; ============================================================================
; 2. Alternative syntax and operand forms
; ============================================================================
alt:
            ld a,b                      ; => 78
            Ld  A , B                   ; => 78
            ADD B                       ; => 80
            ADD A,(HL)                  ; => 86
            SUB A,C                     ; => 91
            AND A,$0F                   ; => E6 0F
            CP A,(IX+1)                 ; => DD BE 01
            JP HL                       ; => E9
            JP IX                       ; => DD E9
            JP (IY)                     ; => FD E9
            EX AF,AF                    ; => 08
            EX HL,DE                    ; => EB
            EX HL,(SP)                  ; => E3
            EX IX,(SP)                  ; => DD E3
            PUSH BC,DE,HL,AF            ; => C5 D5 E5 F5
            POP AF,HL                   ; => F1 E1
            RST 1                       ; => CF
            RST 7                       ; => FF
            RST 38h                     ; => FF
            IN F,(C)                    ; => ED 70
            IN A,(C)                    ; => ED 78
            SL1 A                       ; => CB 37
            SLI B                       ; => CB 30
            LD XH,5                     ; => DD 26 05
            LD LY,A                     ; => FD 6F
            LD HX,LX                    ; => DD 65
            LD A,[1234h]                ; => 3A 34 12
            LD A,(5)                    ; => 3A 05 00
            LD A,(5)+1                  ; => 3E 06
            LD (IX),A                   ; => DD 77 00
            LD (IY + 10),20             ; => FD 36 0A 14
            LD (IX-128),A               ; => DD 77 80
            LD (IX+127),A               ; => DD 77 7F
            LD A,(IX+2*3)               ; => DD 7E 06
            LD A,(IY-1-1)               ; => FD 7E FE
            LD HL,($1234)               ; => 2A 34 12
            LD BC,($1234)               ; => ED 4B 34 12
            LD ($1234),SP               ; => ED 73 34 12
            OUT ($FE),A                 ; => D3 FE
            IN A,($FE)                  ; => DB FE
            im 2                        ; => ED 5E
            JR $                        ; => 18 FE
            JR $-10                     ; => 18 F4
back:       NOP                         ; => 00
            DJNZ back                   ; => 10 FD
            JR fwd1                     ; => 18 01
            NOP                         ; => 00
fwd1:       NOP                         ; => 00
            JR Z,$+129                  ; => 28 7F
            JR NC,$-126                 ; => 30 80
nocolon     NOP                         ; => 00
dbl::       NOP                         ; => 00
lbl:NOP                                 ; => 00

; ============================================================================
; 3. Number formats
; ============================================================================
numbers:
            DB 255, 0FFh, $FF, #FF, 0xFF, %11111111, 0b11111111   ; => FF FF FF FF FF FF FF
            DB 11111111b, 377o, 377q, 255d                         ; => FF FF FF FF
            DB 0ABh, $ab, 0XAB, 10                                 ; => AB AB AB 0A
            DB 'A', "B", 'A'+1, '''', "\"", ";"                    ; => 41 42 42 27 22 3B
            DW 'AB'                     ; => 42 41
            DB -1, -128                 ; => FF 80
            DB 1_000 & 0FFh             ; => E8
            DW 65535, -32768            ; => FF FF 00 80

; ============================================================================
; 4. Expressions and operator precedence
; ============================================================================
expressions:
            DB 2+3*4                    ; => 0E
            DB (2+3)*4                  ; => 14
            DB [2+3]*4                  ; => 14
            DB 10-2-3                   ; => 05
            DB 2*3+4*5                  ; => 1A
            DB 100/7, 100%7, 100 MOD 7  ; => 0E 02 02
            DB -(3-5), +4, - -6         ; => 02 04 06
            DB 1<<4, $80>>3, 1 SHL 2, 64 SHR 1                          ; => 10 10 04 20
            DB $F0&$3C, $F0|$0F, $FF^$0F                                ; => 30 FF F0
            DB $F0 AND $3C, $F0 OR 1, 3 XOR 1                           ; => 30 F1 02
            DB ~$0F & $FF, NOT 0 & $FF                                  ; => F0 FF
            DB HIGH $1234, LOW $1234, HIGH($ABCD), LOW($ABCD)           ; => 12 34 AB CD
            DB 5>3, 5<3, 5==5, 5=5, 5!=5, 5<>4, 3<=3, 4>=5              ; => FF 00 FF FF 00 FF FF 00
            DB 5 GT 3, 5 LT 3, 5 EQ 5, 5 NE 5, 3 LE 3, 4 GE 5           ; => FF 00 FF 00 FF 00
            DB 1 && 0, 1 || 0, !0, !5   ; => 00 FF FF 00
            DB 1+2 == 3                 ; => FF
            DB 1 | 2 == 2               ; => FF
            DB CELLS/256                ; => 03
            DB LOW(ATTRS), HIGH ATTRS   ; => 00 58
here:       DW $                        ; $ is the address of the start of the line
            ASSERT here == $-2
            DW $+2, $+2                 ; both relative to the start of this line
            ASSERT here+2+2 == $-4+2

; ============================================================================
; 5. Symbols: EQU, =, DEFL/SET/:=, forward references, local labels, case
; ============================================================================
symbols:
CONST1      EQU 10
CONST2      = CONST1*2
CONST3:     EQU CONST2+1
            DB CONST1, CONST2, CONST3   ; => 0A 14 15
const1_alias EQU const1                 ; symbols are case-insensitive
            DB CONST1_ALIAS             ; => 0A
cnt         DEFL 1
cnt         DEFL cnt+1
cnt         SET cnt*10
cnt         := cnt+1
            DB cnt                      ; => 15
            DB fwd_const                ; => 63
            LD A,fwd_const              ; => 3E 63
            DW fwd_label-fwd_base       ; => 04 00
fwd_base:   NOP                         ; => 00
            NOP                         ; => 00
            NOP                         ; => 00
            NOP                         ; => 00
fwd_label:
fwd_const   EQU 99

loc1:       NOP                         ; => 00
.loop       DJNZ .loop                  ; => 10 FE
loc2:
.loop       JR .loop                    ; => 18 FE
            JR loc1.loop                ; => 18 FA
            ASSERT loc2.loop == loc2
            ASSERT Start == START

; ============================================================================
; 6. Conditional assembly
; ============================================================================
conditionals:
            IF MODE == 1
            DB $11                      ; => 11
            ELSE
            DB $22
            ENDIF

            IF 0
            DB $33
            ELSEIF MODE > 0
            DB $44                      ; => 44
            ELSEIF 1
            DB $55
            ELSE
            DB $66
            ENDIF

            IFDEF SCREEN
            DB 1                        ; => 01
            ENDIF
            IFNDEF NOT_DEFINED
            DB 2                        ; => 02
            ENDIF
            IFDEF later_symbol          ; only symbols defined so far count
            DB $77
            ELSE
            DB 3                        ; => 03
            ENDIF
            IFE 0
            DB 4                        ; => 04
            ENDIF
            COND 1
            DB 5                        ; => 05
            ENDC
            IF 1
              IF 0
              DB $88
              ELSE
              DB 6                      ; => 06
              ENDIF
            ELSE
              IF 1
              DB $99
              ENDIF
            ENDIF
            IF fwd_const == 99          ; forward reference in a condition
            DB 7                        ; => 07
            ENDIF
            IF 0
            this line is skipped, so it can contain anything !@#
            ENDIF
            IFNB <x>
            DB 8                        ; => 08
            ENDIF
            IFB <>
            DB 9                        ; => 09
            ENDIF

; ============================================================================
; 7. Macros
; ============================================================================
macros:
            FILLMEM $5000, 16           ; => 21 00 50 01 0F 00 36 00 11 01 50 ED B0
            FILLMEM $5800, 768, $38     ; => 21 00 58 01 FF 02 36 38 11 01 58 ED B0
            WAIT 10                     ; => 06 0A 10 FE
            WAIT 20                     ; => 06 14 10 FE
            SWAP2 B,C                   ; => 78 41 4F
            OPTLD                       ; => AF
            OPTLD 7                     ; => 3E 07
            MSG Hello                   ; => 48 65 6C 6C 6F 00
            COUNTDN 3                   ; => 03 02 01
            MAKEVAR speed, $1234        ; => 34 12
            DB speed_lo, speed_hi       ; => 34 12
            CLS                         ; => 21 00 40 01 FF 17 36 00 11 01 40 ED B0 21 00 58 01 FF 02 36 38 11 01 58 ED B0
            DBLIST <1,2,3>              ; => 01 02 03
mlabel:     OPTLD 1                     ; => 3E 01
            ASSERT mlabel == $-2

; ============================================================================
; 8. Repeat blocks
; ============================================================================
repeats:
            REPT 3
            NOP
            ENDR                        ; => 00 00 00
rcount      DEFL 0
            REPT 4
rcount      DEFL rcount+1
            DB rcount
            ENDR                        ; => 01 02 03 04
            REPT 2
              REPT 2
              DB $AA
              ENDR
            DB $BB
            ENDR                        ; => AA AA BB AA AA BB
            REPT 0
            DB $FF
            ENDR                        ; =>
            DUP 2
            DB $CC
            EDUP                        ; => CC CC
            IRP reg, <BC,DE,HL,IX>
            PUSH reg
            ENDM                        ; => C5 D5 E5 DD E5
            IRP v, 1, 2, 3
            DB v*2
            ENDM                        ; => 02 04 06

; ============================================================================
; 9. Data directives
; ============================================================================
data:
            DB "Hello, world",0         ; => 48 65 6C 6C 6F 2C 20 77 6F 72 6C 64 00
            DEFB 1,2                    ; => 01 02
            BYTE 3                      ; => 03
            DEFM "AB"                   ; => 41 42
            DM 'it''s'                  ; => 69 74 27 73
            TEXT "x"                    ; => 78
            ASCII "y"                   ; => 79
            DB "Tab\tNL\n\0\\"          ; => 54 61 62 09 4E 4C 0A 00 5C
            DB "Hi"+$80                 ; => 48 E9
            DW $1234, -2                ; => 34 12 FE FF
            DEFW 1                      ; => 01 00
            WORD 'AB'                   ; => 42 41
            DD $12345678                ; => 78 56 34 12
            DEFD -1                     ; => FF FF FF FF
            DZ "ok"                     ; => 6F 6B 00
            ASCIZ "a"                   ; => 61 00
            DC "OK", "X"                ; => 4F CB D8
            DS 4                        ; => 00 00 00 00
            DEFS 3, $E5                 ; => E5 E5 E5
            BLOCK 2, '-'                ; => 2D 2D
            INCBIN "data.bin"           ; => 00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F
            INCBIN "data.bin", 4, 3     ; => 04 05 06
            BINARY "data.bin", 14       ; => 0E 0F
            ALIGN 16, $FF
            ASSERT ($ & 15) == 0
            .db 1                       ; => 01
            .DW 2                       ; => 02 00
            #include "inc/bytes.inc"    ; => 5A A5
            .include "inc/bytes.inc"    ; => 5A A5

; ============================================================================
; 10. #define text replacement
; ============================================================================
#define BYTEVAL $42
#define emit DB
            emit BYTEVAL                ; => 42
            emit "BYTEVAL"              ; => 42 59 54 45 56 41 4C
#undef emit
            IFDEF BYTEVAL
            DB 1                        ; => 01
            ENDIF
            IFDEF emit
            DB 2
            ENDIF

; ============================================================================
; 11. PHASE / DEPHASE: code assembled to run at another address
; ============================================================================
phase_src:
            PHASE $C000
ph1:        JP ph1                      ; => C3 00 C0
            JR ph1                      ; => 18 FB
            DW $                        ; => 05 C0
            DEPHASE
            ASSERT $ == phase_src + 7
            ASSERT ph1 == $C000

; ============================================================================
; 12. ORG gap (filled with zeros in the binary), checks, END
; ============================================================================
            ORG ($ + $100) & $FF00
gap_target: DB $EE                      ; => EE
            ASSERT (gap_target & $FF) == 0
            ASSERT CONST2 == 20
            ASSERT fwd_label > start
            ASSERT speed_hi = $12, "speed_hi is wrong"
            DISPLAY "test.asm: ", $ - start, " bytes from start"
later_symbol:
            END start

            This text is after END and is never assembled.
