# SPDX-License-Identifier: MIT
"""Flat plates from a STEP file (Onshape export, AP242) as FeatureScript test data.

Usage: python3 -I step_plates.py <file.step> <PREFIX> <out.fs>
For every solid: its largest planar face's loops (lines, arcs, circles) and its thickness, written as
const <PREFIX>_<NAME IN CAPITALS> = { "name", "t", "curves" } with curves [1, line] [2, arc: start, mid, end]
[3, circle: centre, radius] in mm, plus plateFromCurves() that rebuilds the solid (it needs drill() from
nest-test.fs). Needs numpy.
"""
import re, math, sys
import numpy as np
t=open(sys.argv[1],errors='replace').read()
d=t[t.index('DATA;')+5:].replace('\n','')
E={int(k):v for k,v in re.findall(r'#(\d+)=(.*?);(?=#|END|/)',d)}
def refs(s): return [int(x) for x in re.findall(r'#(\d+)',s)]
def pt(i): return np.array([float(x) for x in re.search(r'\(([^()]*)\)\)?$',E[i]).group(1).split(',')])
def ax(i):
    r=refs(E[i]); return pt(r[0]),pt(r[1]),pt(r[2]) if len(r)>2 else None
def vp(i): return pt(refs(E[i])[0])
out=[]
unit=re.findall(r'SI_UNIT\([^)]*\)',d); print(set(unit))
for sid in sorted(k for k,v in E.items() if v.startswith('MANIFOLD_SOLID_BREP')):
    name=re.search(r"'([^']*)'",E[sid]).group(1)
    shell=refs(E[sid])[0]; best=None; planes=[]
    for f in refs(E[shell]):
        r=refs(E[f]); surf=r[-1]
        if not E[surf].startswith('PLANE'): continue
        o,z,x=ax(refs(E[surf])[0]); sense='.T.' in E[f][-5:]
        loops=[]
        for b in r[:-1]:
            el=refs(E[b])[0]; loop=[]
            for oe in refs(E[el]):
                ec=refs(E[oe])[-1]; a,bv,cv=refs(E[ec])[:3]; same=E[ec].rstrip(')').endswith('.T.')
                loop.append((vp(a),vp(bv),cv,same,a==bv))
            loops.append(loop)
        ext=np.array([p for l in loops for e in l for p in e[:2]])
        y=np.cross(z,x); uv=(ext-o)@np.array([x,y]).T
        size=np.prod(uv.max(0)-uv.min(0)) if len(uv)>1 else 0
        planes.append((size,o,z if sense else -z,loops,x))
    planes.sort(key=lambda p:-p[0]); _,o,n,loops,x=planes[0]
    n=n/np.linalg.norm(n); x=x/np.linalg.norm(x); y=np.cross(n,x)
    T=max(abs((p[1]-o)@n) for p in planes if abs(p[2]@n)>.999)
    L2=lambda p:np.array([(p-o)@x,(p-o)@y])
    curves=[]
    for l in loops:
        lc=[]
        for a,b,cv,same,closed in l:
            if E[cv].startswith('LINE'): lc.append(('L',L2(a),L2(b)))
            else:
                r=refs(E[cv]); c,z,xr=ax(r[0]); rad=float(E[cv].rstrip(')').split(',')[-1])
                if closed: lc.append(('C',L2(c),rad)); continue
                yr=np.cross(z,xr); ang=lambda p: math.atan2((p-c)@yr,(p-c)@xr)
                s,e=(ang(a),ang(b)) if same else (ang(b),ang(a))
                if e<=s: e+=2*math.pi
                m=(s+e)/2; mid=c+rad*(math.cos(m)*xr+math.sin(m)*yr)
                lc.append(('A',L2(a),L2(mid),L2(b)))
        curves.append(lc)
    allp=np.array([p for l in curves for c in l for p in c[1:] if not isinstance(p,float)])
    print(name,'thickness',round(T,3),'loops',len(curves),'size',(allp.max(0)-allp.min(0)).round(2))
    out.append((name,T,curves))
scale=1000 if any('$' in u and 'METRE' in u for u in unit) and not any('MILLI' in u for u in unit) else 1
print('scale',scale)
fs='''
function plateFromCurves(context is Context, id is Id, curves is array, t is number) returns Query
{
    const sk = newSketchOnPlane(context, id + "sk", { "sketchPlane" : XY_PLANE });
    for (var i = 0; i < size(curves); i += 1)
    {
        const c = curves[i];
        if (c[0] == 1)
            skLineSegment(sk, "l" ~ i, { "start" : vector(c[1], c[2]) * MM, "end" : vector(c[3], c[4]) * MM });
        else if (c[0] == 2)
            skArc(sk, "a" ~ i, { "start" : vector(c[1], c[2]) * MM, "mid" : vector(c[3], c[4]) * MM, "end" : vector(c[5], c[6]) * MM });
    }
    skSolve(sk);
    opExtrude(context, id + "ex", { "entities" : qSketchRegion(id + "sk", true), "direction" : vector(0, 0, 1), "endBound" : BoundingType.BLIND, "endDepth" : t * MM });
    opDeleteBodies(context, id + "del", { "entities" : qCreatedBy(id + "sk", EntityType.BODY) });
    const body = qUnion(evaluateQuery(context, qCreatedBy(id + "ex", EntityType.BODY)));
    for (var i = 0; i < size(curves); i += 1)
        if (curves[i][0] == 3)
            drill(context, id + ("h" ~ i), body, curves[i][3], [[curves[i][1], curves[i][2]]]);
    return body;
}
'''
def num(v): return repr(round(float(v)*scale,6))
for name,T,curves in out:
    # outer loop = biggest
    def ext(l):
        p=np.array([q for c in l for q in c[1:] if not isinstance(q,float)]); return np.prod(p.max(0)-p.min(0))
    items=[]
    k=max(range(len(curves)),key=lambda i:ext(curves[i]))
    for i,l in enumerate(curves):
        for c in l:
            if c[0]=='L' : items.append('[1, '+', '.join(num(v) for p in c[1:] for v in p)+']')
            elif c[0]=='A': items.append('[2, '+', '.join(num(v) for p in c[1:] for v in p)+']')
            else: items.append('[3, %s, %s, %s]'%(num(c[1][0]),num(c[1][1]),num(c[2])))
    fs+='const %s_%s = { "name" : "%s", "t" : %s, "curves" : [%s] };\n'%(sys.argv[2],re.sub(r'[^A-Z0-9]+','_',name.upper()).strip('_'),name,num(T),', '.join(items))
open(sys.argv[3],'w').write(fs)
