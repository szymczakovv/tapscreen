    .section .rodata
    .balign 64
    .global assets_bin
assets_bin:
    .incbin "assets.bin"
    .balign 64
    .global standby_bin
standby_bin:
    .incbin "standby.bin"
    .section .note.GNU-stack,"",%progbits
