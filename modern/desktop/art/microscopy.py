"""Author the fictional optical-relief atlas (NumPy, Pillow, SciPy; never run during the game).

python modern/desktop/art/microscopy.py [--proof proof.png]
Cells carry their native lineage pigment. The atlas supplies light and shadow, not a baked-in species colour.
"""
import argparse
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import distance_transform_edt, gaussian_filter

OUT = Path(__file__).resolve().parents[1] / "src/Darwinbots.Desktop/Assets/Microscopy"
N = 256                      # A macro body is at most 240 screen pixels across.
p = (np.arange(N) + .5) * 2 / N - 1
x, y = np.meshgrid(p, p)
t = np.linspace(0, 2 * np.pi, 160, endpoint=False)
cs, sn = np.cos(t), np.sin(t)


def contour(kind):
    if kind == 0:             # A soft rod with overlapping lobes at each pole.
        return .93*np.sign(cs)*abs(cs)**.72, .62*sn*(.95-.09*np.cos(2*t))+.045*cs*cs
    if kind == 1:             # An asymmetric, tapered crescent.
        return .93*cs, .51*sn*(1-.14*cs)-.18+.44*cs*cs+.09*cs
    if kind == 2:             # A soft trifold disk.
        k=.81+.095*np.cos(3*t-.52)+.032*np.sin(2*t)
        return k*cs,k*sn
    if kind == 3:             # A glass lance, broad in the middle, pinched at the tips.
        return .96*cs,.58*sn*(.52+.48*sn**2)+.095*cs
    # An icosahedral courier in the game's packet layer, not a living animal.
    k=.48+.11*(np.cos(6*t)+1)/2+.29*np.maximum(0,np.cos(6*t))**8
    return k*cs,k*sn


def profile(cx,cy,rx,ry,tilt=0):
    dx,dy=x-cx,y-cy
    return np.hypot((dx*np.cos(tilt)+dy*np.sin(tilt))/rx, (dy*np.cos(tilt)-dx*np.sin(tilt))/ry)


def ring(d,position,width):
    return np.exp(-((d-position)/width)**2)


def curved_band(path, width):
    canvas=Image.new('L',(N,N))
    ImageDraw.Draw(canvas).line(list(zip((path[0]+1)*N/2,(path[1]+1)*N/2)),fill=255,width=1)
    return np.exp(-(distance_transform_edt(np.asarray(canvas)==0)/(width*N/2))**2)


def waterdrop(cx,cy,rx,ry,tilt):
    d=profile(cx,cy,rx,ry,tilt)
    catch=profile(cx-.24*rx,cy-.29*ry,rx*.21,ry*.18,tilt)
    return -.22*np.exp(-d*d*1.75)-.23*ring(d,.84,.14)+.22*ring(d,1.03,.1)+.28*np.exp(-catch**2)


def condensed_ribbon(cx,cy,span,drift,phase):
    u = np.linspace(0,1,240)
    arc = np.sin(np.pi*u)**.52
    hx = cx + span*(u-.5) + .048*arc*np.sin(14*u+phase)
    hy = cy + drift*(u-.5) + .15*arc*np.sin(10*u+phase)
    wide=curved_band((hx,hy),.048)
    lip=curved_band((hx,hy-.015),.013)
    core=curved_band((hx,hy+.01),.011)
    return -.26*wide+.31*lip-.24*core


def optical_material(kind):
    a,b=contour(kind)
    field=Image.new('L',(N,N))
    ImageDraw.Draw(field).polygon(list(zip((a+1)*N/2,(b+1)*N/2)),fill=255)
    mask=np.asarray(field)/255
    depth=(distance_transform_edt(mask)-distance_transform_edt(1-mask))*2/N
    # Interior volume, a paired cuticle and distinct dark/bright edge at grazing incidence.
    soft=gaussian_filter(depth,1.15)
    v,u=np.gradient(soft,2/N)
    rimlight=np.clip(.77*u+.63*v,-1,1)
    grey=-.09+.26*rimlight*np.exp(-np.maximum(depth,0)/.22)-.48*ring(depth,.032,.021)
    grey+=.68*ring(depth,.062,.012)+.16*ring(depth,.094,.021)-.25*ring(depth,.15,.018)
    grey+=.22*rimlight*ring(depth,.13,.05)
    # Correlated refractive grain confined to the interior; still frames remain still.
    rng=np.random.default_rng(415+kind)
    grain=rng.normal(size=x.shape)
    grey+=gaussian_filter(grain,1.1)*.055+gaussian_filter(grain,4)*.23
    if kind != 4:
        lens=np.exp(-profile(-.28,-.20,.63,.29,-.38)**2)
        shadow=np.exp(-profile(.17,.21,.73,.29,-.23)**2)
        grey+=np.clip(depth/.14,0,1)*(.25*lens-.33*shadow)
        # Defocused contents at another optical plane; no added render layer.
        haze=gaussian_filter(grain,12)
        grey+=np.clip(depth/.16,0,1)*np.clip(haze*2.1,-.10,.10)
    inner=np.zeros_like(x)
    if kind in (0,1,2):
        if kind==0:
            inner+=condensed_ribbon(-.045,-.035,.92,.13,.18)
            inner+=condensed_ribbon(-.08,.09,.61,-.12,1.35)*.58
            droplets=[(-.57,-.15,.14,.11,-.2),(.43,.16,.19,.13,.2),(-.29,.27,.11,.09,-.4),
                      (.48,-.23,.135,.10,-.6),(-.47,.11,.07,.055,0),(.13,-.29,.077,.06,0)]
        elif kind==1:
            u=np.linspace(0,1,200)
            for lane in range(3):
                hx=-.62+u*1.22
                hy=-.21+.43*hx**2+(.078*(lane-1))+.032*np.sin(u*12+lane)
                inner+=-.23*curved_band((hx,hy),.033)+.23*curved_band((hx,hy-.022),.011)
            droplets=[(-.45,.065,.17,.105,-.25),(.40,.035,.17,.13,.43),(-.08,.09,.10,.06,0),
                      (.13,-.40,.085,.065,0)]
        else:
            # Reticulated central rosette: merged arcs, with light caught at each junction.
            d=profile(-.06,-.04,.40,.31,-.3)
            ridge=d+.13*np.sin(np.arctan2(y+.04,x+.06)*5)
            inner+=-.28*ring(ridge,.80,.17)+.28*ring(ridge,.93,.083)-.14*np.exp(-d*d)
            for j in range(5):
                phi=j*np.pi*2/5-.42
                inner+=waterdrop(-.06+.16*np.cos(phi),-.04+.135*np.sin(phi),.072,.056,phi)
            droplets=[(-.42,.20,.14,.10,-.8),(.32,-.21,.15,.12,-.45),(.27,.27,.16,.10,.6)]
        for drop in droplets: inner+=waterdrop(*drop)
        # Faint grain condensed into small inclusions, not screen-space visual noise.
        for _ in range(33):
            cx,cy=rng.uniform(-.72,.72),rng.uniform(-.42,.42)
            r=rng.uniform(.016,.040)
            inner+=waterdrop(cx,cy,r,r*.79,0)*.68
    elif kind==3:
        # Two opposite rib fans and a pale central raphe, from pole to pole.
        for sign in [-1,1]:
            for i in range(-6,7):
                hx=i*.11
                u=np.linspace(.03,1,95)
                length=.38*(1-abs(hx)**1.5)
                xx=hx+sign*.055*u-.23*hx*u**1.6
                yy=.095*xx+sign*(.032+length*u)
                inner+=-.33*curved_band((xx,yy),.022)+.24*curved_band((xx-.014,yy),.010)
                for f in [.35,.68]:
                    inner+=-.30*np.exp(-((x-np.interp(f,u,xx))/.017)**2-((y-np.interp(f,u,yy))/.019)**2)
        inner+=.38*ring(y-.095*x,0,.017)-.23*ring(y-.095*x,.030,.010)
        for cx in [-.38,.31]: inner+=waterdrop(cx,.095*cx,.14,.057,.09)
    else:
        angle=np.arctan2(y,x)
        rad=np.hypot(x,y)
        # Broad directional facets and panel seams distinguish it from the cellular forms.
        wedge=(angle+np.pi/6)%(np.pi/3)-np.pi/6
        sector=np.floor((angle+np.pi/6)/(np.pi/3))
        grey+=.38*np.cos(sector*np.pi/3+.74)*(1-np.minimum(rad,1))
        inner+=.25*ring(rad*np.cos(wedge),.33,.030)-.27*ring(rad*np.cos(wedge),.28,.022)
        inner-=.26*ring(np.sin(wedge)*rad,0,.015)*np.clip((rad-.24)*8,0,1)
        inner+=.38*np.exp(-(profile(-.066,-.065,.11,.09,-.4)**2))
    grey=np.clip(grey+np.clip((depth-.094)/.058,0,1)*inner,-.90,.91)
    rgba=np.zeros((N,N,4),dtype='uint8')
    rgba[:,:,:3]=np.where((grey>0)[:,:,None],[244,255,234],[4,23,38])
    rgba[:,:,3]=np.rint(abs(grey)*mask*255)
    body=Image.fromarray(rgba)
    # One pre-baked soft diffraction halo: no multi-pass blur or per-individual allocations.
    opacity=np.clip(.21*ring(depth,-.020,.015)+.055*ring(depth,-.044,.025),0,1)*(1-mask)
    outer=Image.new('RGBA',(N,N),(153,221,222,0))
    outer.putalpha(Image.fromarray(np.uint8(255*opacity)))
    if kind in (0,1):
        u=np.linspace(0,1,100)
        # A couple of fine grazing filaments stay inside the specimen tile.
        for offset in [-.027,.023]:
            hx=-.82-.13*np.sin(u*2.8)+.36*u*u
            hy=(.08 if kind==0 else .27)-.82*u+.046*np.sin(u*11)+offset*np.sin(u*np.pi)
            xy=list(zip((hx+1)*N/2,(hy+1)*N/2))
            ImageDraw.Draw(outer).line(xy,fill=(183,228,224,146),width=1)
    d='M'+' L'.join(f'{u:.3f},{v:.3f}' for u,v in zip(a,b))+' Z'
    return d,Image.alpha_composite(outer,body),field


if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('--proof',type=Path)
    opts=parser.parse_args()
    atlas=Image.new('RGBA',(N*5,N))
    proof=Image.new('RGB',atlas.size,(22,41,51))
    paths=[]
    for i,pigment in enumerate(['#54cbbd','#efad6e','#c991c0','#abd177','#ec9c89']):
        d,tile,mask=optical_material(i)
        paths.append(d)
        atlas.paste(tile,(i*N,0))
        proof.paste(pigment,(i*N,0,(i+1)*N,N),mask)
        proof.paste(tile,(i*N,0),tile)
    OUT.mkdir(parents=True,exist_ok=True)
    (OUT/'contours.txt').write_text('\n'.join(paths)+'\n',encoding='ascii')
    atlas.save(OUT/'relief.png', optimize=True)
    # Minifying a full inspection tile in a single sample makes bright membranes
    # sparkle and dark inclusions vanish. Filter each tile in isolation so the
    # neighbouring lineage never bleeds across the edge of a mip.
    for name, pixels in [('overview',24),('colony',72)]:
        strip=Image.new('RGBA',(pixels*5,pixels))
        for i in range(5):
            source=atlas.crop((i*N,0,(i+1)*N,N))
            tile=source.resize((pixels,pixels),Image.Resampling.LANCZOS)
            if name=='overview':
                tile.putalpha(tile.getchannel('A').point(lambda a: round(a*.84)))
            strip.paste(tile,(i*pixels,0))
        strip.save(OUT/f'relief-{name}.png',optimize=True)
    if opts.proof: proof.save(opts.proof)
