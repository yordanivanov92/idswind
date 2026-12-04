import struct, sys, datetime, os

FT = {1:'A',2:'D',3:'S',4:'I',5:'$',6:'N',9:'L',0xC:'M',0xD:'B',0xE:'F',0xF:'O',0x10:'G',0x14:'T',0x15:'@',0x16:'+',0x17:'#',0x18:'Y'}

class Table:
    def __init__(s, path, enc='cp1252'):
        s.path=path; s.enc=enc
        d=s.d=open(path,'rb').read()
        s.recsize,s.hdrsize=struct.unpack_from('<HH',d,0)
        s.ftype=d[4]; s.blksize=d[5]*1024
        s.nrecs=struct.unpack_from('<I',d,6)[0]
        s.firstblk=struct.unpack_from('<H',d,0x0E)[0]
        s.nfields=struct.unpack_from('<H',d,0x21)[0]
        s.nkeys=struct.unpack_from('<H',d,0x23)[0]
        s.encrypt=struct.unpack_from('<I',d,0x25)[0]
        s.ver=d[0x39]
        off = 0x78 if (s.ver>=5 and s.ftype in (0,2)) else 0x58
        s.fields=[]
        for i in range(s.nfields):
            t,sz=d[off+2*i],d[off+2*i+1]; s.fields.append([FT.get(t,hex(t)),sz,None])
        p=off+2*s.nfields+4+4*s.nfields
        # table name
        tnl = 261 if s.ver>=0x0C else 79
        p+=tnl
        for f in s.fields:
            e=d.index(b'\0',p); f[2]=d[p:e].decode(enc,'replace'); p=e+1
        mb=os.path.splitext(path)[0]
        s.mb=None
        for ext in ('.MB','.mb'):
            if os.path.exists(mb+ext): s.mb=open(mb+ext,'rb').read()
    def schema(s):
        return [(n,t,sz) for t,sz,n in s.fields]
    def blob(s, raw):
        n=len(raw); inline=raw[:n-10]
        off,ln,mod=struct.unpack_from('<IIH',raw,n-10)
        if ln==0: return None
        if ln<=n-10 and off==0: return inline[:ln]
        if s.mb is None: return b'<noMB>'
        idx=off&0xFF; bo=off&0xFFFFFF00
        if idx==0xFF:
            return s.mb[bo+9:bo+9+ln]
        e=bo+12+idx*5
        o,ld,m,lm=struct.unpack_from('<BBHB',s.mb,e)
        L=(ld-1)*16+lm if ld else lm
        return s.mb[bo+o*16:bo+o*16+ln]
    def val(s,t,raw):
        if t=='A':
            v=raw.split(b'\0',1)[0]; return v.decode(s.enc,'replace') if v else None
        if t in 'MBFOG': return s.blob(raw)
        if not any(raw): return None
        b=bytearray(raw)
        if t in 'DIS+T':
            if b[0]&0x80: b[0]&=0x7F
            else: b=bytearray(x^0xFF for x in b)  # negative
            v=int.from_bytes(b,'big',signed=False)
            if not (raw[0]&0x80): v=-(v+1) if t!='D' else v
            if t=='D':
                try: return datetime.date(1,1,1)+datetime.timedelta(days=v-1)
                except: return ('baddate',v)
            if t=='T': return datetime.timedelta(milliseconds=v)
            return v
        if t in 'N$@':
            if b[0]&0x80: b[0]&=0x7F
            else: b=bytearray(x^0xFF for x in b)
            v=struct.unpack('>d',bytes(b))[0]
            if t=='@':
                try: return datetime.datetime(1,1,1)+datetime.timedelta(milliseconds=v)-datetime.timedelta(days=1)
                except: return ('badts',v)
            return v
        if t=='L': return bool(b[0]&0x7F)
        return raw.hex()
    def records(s):
        blk=s.firstblk; seen=set()
        while blk and blk not in seen:
            seen.add(blk)
            bo=s.hdrsize+(blk-1)*s.blksize
            nxt,prv,add=struct.unpack_from('<HHh',s.d,bo)
            n=add//s.recsize+1 if add>=0 else 0
            for i in range(n):
                r=bo+6+i*s.recsize; p=r; row={}
                for t,sz,nm in s.fields:
                    row[nm]=s.val(t,s.d[p:p+sz]); p+=sz
                yield row
            blk=nxt

if __name__=='__main__':
    t=Table(sys.argv[1])
    print(os.path.basename(sys.argv[1]),'recs',t.nrecs,'ver',hex(t.ver),'type',t.ftype,'enc',t.encrypt,'keys',t.nkeys)
    for f in t.schema(): print('  ',f)
    n=int(sys.argv[2]) if len(sys.argv)>2 else 5
    for i,r in enumerate(t.records()):
        if i>=n: break
        print({k:(v[:60] if isinstance(v,bytes) else v) for k,v in r.items()})
