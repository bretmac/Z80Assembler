; Z80Assembler regression test: diagnostics.
; A trailing "error:" comment on a line names an error that must be reported on that
; line (its text must appear in the message). Any other error fails the test.

            ORG 0
dup:        NOP
dup:        NOP                         ; error: already defined
            LD A,nosuch                 ; error: Undefined symbol 'nosuch'
            JR far                      ; error: out of range
            LD (IX+200),A               ; error: displacement 200
            LD H,IXL                    ; error: Invalid operands for LD
            LD A,256                    ; error: does not fit in a byte
            LD A,'AB'                   ; error: does not fit in a byte
            LD BC,$10000                ; error: does not fit in a word
            INCLUDE "no-such-file.inc"  ; error: File not found
            FROBNICATE A                ; error: Unknown instruction
            RST 9                       ; error: Invalid RST
            IM 3                        ; error: Invalid interrupt mode
            BIT 8,A                     ; error: Bit number
            JR PO,$                     ; error: Invalid condition
            JP (1234h)                  ; error: expects an address
            ADD IX,HL                   ; error: Invalid operands for ADD
            LD A,(BC+1)                 ; error: Undefined symbol 'BC'
            DB 1/0                      ; error: Division by zero
            DB                          ; error: Missing data
            DB 1+                       ; error: Unexpected end of expression
            DS -1                       ; error: Invalid DS size
            ASSERT 1 == 2               ; error: Assertion failed
            ERROR "custom message"      ; error: custom message
            ENDIF                       ; error: ENDIF without IF
            ENDM                        ; error: ENDM without MACRO
            EXITM                       ; error: EXITM outside a macro
            LOCAL x                     ; error: LOCAL is only allowed
            EXTERN ext                  ; error: External symbols are not supported
A:          NOP                         ; error: register or condition name
            NOP 1                       ; error: NOP takes no operands
            LD A,                       ; error: Missing operand
            ORG $10000                  ; error: outside $0000-$FFFF
BADMAC      MACRO
            LD A,999                    ; error: does not fit in a byte
            ENDM
            BADMAC
far         EQU 1000
            IF 1                        ; error: IF without matching ENDIF
