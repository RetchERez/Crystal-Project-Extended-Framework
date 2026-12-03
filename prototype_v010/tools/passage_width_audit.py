"""Measure actual transverse breathing room, not just centerline reachability."""


def cross_section_width(world,point,direction,max_side=6):
    if not world.is_walkable(point):return 0
    dx,dz=direction;px,pz=-dz,dx;total=1
    for sign in (-1,1):
        for distance in range(1,max_side+1):
            q=point[0]+px*distance*sign,point[1],point[2]+pz*distance*sign
            if not world.is_walkable(q):break
            total+=1
    return total


def audit_passage_widths(world):
    errors=[];samples=0;minimum=999;routes=[]
    for region,paths in world.independent_region_paths().items():
        for label in ('main','secondary'):
            path=paths[label];narrow=[]
            for index,p in enumerate(path):
                directions=set()
                if index:directions.add((p[0]-path[index-1][0],p[2]-path[index-1][2]))
                if index+1<len(path):directions.add((path[index+1][0]-p[0],path[index+1][2]-p[2]))
                for direction in directions:
                    width=cross_section_width(world,p,direction);samples+=1;minimum=min(minimum,width)
                    if width<3:narrow.append({'point':p,'width':width,'direction':direction})
            if narrow:errors.append({'region':region,'route':label,'pinches':narrow})
            routes.append({'region':region,'route':label,'cells':len(path),'pinches':len(narrow)})
    arches=[(name,p['inner_gate'],3,(1,0)) for name,p in world.poi.items()]
    arches.extend([('Castle story threshold',world.castle['gate'],2,(1,0)),
                   ('Tutorial story threshold',world.fall_cave['exit_gate'],2,(1,0)),
                   ('Gaia ground entrance',world.gaia_design['door'],3,(0,1)),
                   ('Gaia branch balcony',world.gaia_design['balcony']['entry_arch'],3,(0,1))])
    thresholds=[]
    for name,p,height,direction in arches:
        width=cross_section_width(world,p,direction)
        clear=all(world.voxel(p[0],p[1]+h,p[2])&255==0 for h in range(height))
        header=world.voxel(p[0],p[1]+height,p[2])&255!=0
        if width<3 or not clear or not header:errors.append({'threshold':name,'width':width,'height':height,'clear':clear,'header':header})
        thresholds.append({'name':name,'point':p,'measured_width':width,'clear_height':height})
    cave_lines=[([(x,117,564) for x in range(300,322)],(1,0)),
                ([(321,117,z) for z in range(564,587)],(0,1)),
                ([(x,117,586) for x in range(321,335)],(1,0))]
    cave_samples=0
    for path,direction in cave_lines:
        for p in path:
            cave_samples+=1;width=cross_section_width(world,p,direction)
            if width<3:errors.append({'tutorial_main_passage':p,'width':width})
    all_stairs=[*world.gaia_design['stairs'],*world.gaia_design.get('balcony_ascent',{}).get('stairs',[])]
    for stair in all_stairs:
        sx,sy,sz=stair['start'];dx,dz=stair['direction']
        for t in range(9):
            p=sx+dx*t,sy+t,sz+dz*t
            if cross_section_width(world,p,(dx,dz))<3:errors.append({'gaia_stair_pinch':p})
    return {'passed':not errors,'errors':errors,'regional_routes':routes,
            'cross_sections_measured':samples,'minimum_required_route_width':minimum,
            'thresholds':thresholds,'tutorial_passage_cross_sections':cave_samples,
            'policy':'Main routes/stairs/cavern passages and both HQ arches are at least3wide. Two story thresholds retain2high stock-door lintels to prevent a jumping bypass; ordinary house doors and bedside furniture aisles are outside this main-passage policy.',
            'limits':'Static native-grid widths. Native entity-door collision/flag behavior and controller traversal are verified separately.'}
