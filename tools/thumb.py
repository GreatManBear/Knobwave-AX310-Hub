# a small Thumb (Cortex-M0) reader: thumb.py file > listing
import sys,struct
b=open(sys.argv[1],'rb').read(); H=lambda a:struct.unpack_from('<H',b,a)[0]; W=lambda a:struct.unpack_from('<I',b,a)[0]
C=['eq','ne','cs','cc','mi','pl','vs','vc','hi','ls','ge','lt','gt','le','al','svc']; R=lambda n:{13:'sp',14:'lr',15:'pc'}.get(n,f'r{n}')
def s(a):
    if not 0<a<len(b): return ''
    e=b.find(b'\0',a,a+60); t=b[a:e] if e>a+2 else b''; return ' "'+t.decode('latin1').replace('\n','\\n').replace('\r','')+'"' if t and all(32<=c<127 or c in(10,13) for c in t) else ''
def rl(m,x=''): return '{'+','.join([f'r{i}' for i in range(8) if m>>i&1]+([x] if x else []))+'}'
def dis(a):
    i=H(a); t=i>>11; d=i&7; m=i>>3&7; o=i>>6&31
    if t<3: return f'{["lsls","lsrs","asrs"][t]} r{d},r{m},#{o}',2
    if t==3: return f'{["adds","subs"][i>>9&1]} r{d},r{m},{"#" if i>>10&1 else "r"}{i>>6&7}',2
    if t<8: return f'{["movs","cmp","adds","subs"][t-4]} r{i>>8&7},#{i&255:#x}',2
    if i>>10==16: return f'{["ands","eors","lsls","lsrs","asrs","adcs","sbcs","rors","tst","rsbs","cmp","cmn","orrs","muls","bics","mvns"][i>>6&15]} r{d},r{m}',2
    if i>>10==17:
        op=i>>8&3; D=d|(i>>4&8); M=i>>3&15
        return (f'{["add","cmp","mov"][op]} {R(D)},{R(M)}' if op<3 else f'{"blx" if i>>7&1 else "bx"} {R(M)}'),2
    if t==9: p=(a+4&~3)+(i&255)*4; return f'ldr r{i>>8&7},={W(p):#x}{s(W(p))}' if p+4<=len(b) else '?',2
    if i>>12==5: return f'{["str","strh","strb","ldrsb","ldr","ldrh","ldrb","ldrsh"][i>>9&7]} r{d},[r{m},r{i>>6&7}]',2
    if i>>13==3: k=i>>12&1; return f'{"ldr" if i>>11&1 else "str"}{"b" if k else ""} r{d},[r{m},#{o*(1 if k else 4):#x}]',2
    if i>>12==8: return f'{"ldrh" if i>>11&1 else "strh"} r{d},[r{m},#{o*2:#x}]',2
    if i>>12==9: return f'{"ldr" if i>>11&1 else "str"} r{i>>8&7},[sp,#{(i&255)*4:#x}]',2
    if t==20: p=(a+4&~3)+(i&255)*4; return f'adr r{i>>8&7},{p:#x}{s(p)}',2
    if t==21: return f'add r{i>>8&7},sp,#{(i&255)*4:#x}',2
    if i>>8==0xb0: return f'{"sub" if i>>7&1 else "add"} sp,#{(i&127)*4:#x}',2
    if i>>9==0x5a: return 'push '+rl(i&255,'lr' if i>>8&1 else ''),2
    if i>>9==0x5e: return 'pop '+rl(i&255,'pc' if i>>8&1 else ''),2
    if i>>8==0xb2: return f'{["sxth","sxtb","uxth","uxtb"][i>>6&3]} r{d},r{m}',2
    if i>>8==0xba: return f'{["rev","rev16","?","revsh"][i>>6&3]} r{d},r{m}',2
    if i>>12==12: return f'{"ldm" if i>>11&1 else "stm"} r{i>>8&7}!,{rl(i&255)}',2
    if i>>12==13:
        o=i&255; o-=256*(o>>7); return f'b{C[i>>8&15]} {a+4+o*2:x}',2
    if t==28: o=i&2047; o-=2048*(o>>10); return f'b {a+4+o*2:x}',2
    if t==30 and a+4<=len(b) and H(a+2)>>14==3 and H(a+2)>>12&1:
        j=H(a+2); S=i>>10&1; I1=1-((j>>13&1)^S); I2=1-((j>>11&1)^S); o=(S<<24)|(I1<<23)|(I2<<22)|((i&1023)<<12)|((j&2047)<<1); o-=(S<<25); return f'bl {a+4+o:x}',4
    return f'.half {i:04x}',2
if __name__=='__main__':
    a=0xc0
    while a<len(b)-1: x,n=dis(a); print(f'{a:x}: {x}'); a+=n
