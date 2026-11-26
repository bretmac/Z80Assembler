; ----------------------------------------------------------------------------
; Included by test.asm: constants and macros (generates no bytes by itself).
; ----------------------------------------------------------------------------

SCREEN      EQU $4000                   ; label + EQU
ATTRS       equ SCREEN+$1800            ; lower-case directive, expression
CELLS       =   32*24                   ; '=' form
            IFNDEF MODE                 ; not defined yet, so give it a default
MODE        EQU 1
            ENDIF

; Classic "NAME MACRO params" form with a default parameter value.
FILLMEM     MACRO dest, count, value=0
            LD HL,dest
            LD BC,count-1
            LD (HL),value
            LD DE,dest+1
            LDIR
            ENDM

; "MACRO name params" form with a LOCAL label (unique per expansion).
            MACRO WAIT n
            LOCAL again
            LD B,n
again:      DJNZ again
            ENDM

; Positional parameters \1 \2 (no named parameters).
SWAP2       MACRO
            LD A,\1
            LD \1,\2
            LD \2,A
            ENDM

; IFB and EXITM.
OPTLD       MACRO val
            IFB <val>
            XOR A
            EXITM
            ENDIF
            LD A,val
            ENDM

; &param inside a string.
MSG         MACRO text
            DB "&text",0
            ENDM

; '&' concatenation and \@ (unique number per expansion).
MAKEVAR     MACRO name, value
name&_lo    EQU LOW(value)
name&_hi    EQU HIGH(value)
var\@:      DW value
            ENDM

; Recursive macro with a terminating condition.
COUNTDN     MACRO n
            IF n > 0
            DB n
            COUNTDN n-1
            ENDIF
            ENDM

; A macro that calls other macros.
CLS         MACRO
            FILLMEM SCREEN, $1800
            FILLMEM ATTRS, $300, $38
            ENDM

; An argument containing commas, passed as <...>.
DBLIST      MACRO items
            DB items
            ENDM
