/* emulator only: login shell that restores QEMU_CPU, which dropbear clears */
static long sc(long n,long a,long b,long c){register long a7 asm("a7")=n,a0 asm("a0")=a,a1 asm("a1")=b,a2 asm("a2")=c;asm volatile("ecall":"+r"(a0):"r"(a7),"r"(a1),"r"(a2):"memory");return a0;}
static char *env[]={"QEMU_CPU=thead-c906","PATH=/usr/sbin:/usr/bin:/sbin:/bin","HOME=/root",0};
__attribute__((used)) void go(long *sp){ sp[1]=(long)"ash"; sc(221,(long)"/bin/ash",(long)(sp+1),(long)env); sc(93,127,0,0); }
asm(".globl _start\n_start: mv a0, sp\n j go\n");
