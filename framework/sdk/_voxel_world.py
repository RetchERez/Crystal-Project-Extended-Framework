#!/usr/bin/env python3
"""Inspect Crystal Project 3D voxel chunks inside field.dat/arena.dat/title.dat.

Confirmed from supplied build:
- file begins u16=5, then ZIP, with a world-named entry;
- that entry begins two u32-length-prefixed sections (config text, index text),
  u32 chunk count, chunk-index rows of four int32 (x,z,offset,length),
  u32 index-end-offset, u32 total compressed length, then bytes;
- each compressed chunk is a ZIP of y<N>.dat slices and optional data;
- regular slices have a 13-byte header and 4096 little-endian uint32 voxels.

No claim that byte packing or local coordinate order is fully understood.
"""
import io,zipfile,struct,collections,hashlib,json,math,re,pathlib,argparse

Y_SLICE = re.compile(r'^y(\d+)\.dat$')
class WorldVoxelData:
 def __init__(self,p):
    self.path=pathlib.Path(p)
    self.full=self.path.read_bytes()
    if self.full[:2] != b'\x05\x00':raise ValueError('Unsupported outer version')
    self.zip=zipfile.ZipFile(io.BytesIO(self.full[2:]))
    self.name=self.path.name
    if self.name not in self.zip.namelist():
       names=[n for n in self.zip.namelist() if n.endswith('.dat') and '/' not in n]
       if len(names)!=1:raise ValueError('Cannot uniquely identify world data entry')
       self.name=names[0]
    self.raw=self.zip.read(self.name)
    p=0
    lengths=[]
    for _ in range(2):
      n=struct.unpack_from('<I',self.raw,p)[0]
      if n>len(self.raw)-p-4:raise ValueError('Invalid leading string')
      lengths.append((p,n));p+=4+n
    self.config=self.raw[lengths[0][0]+4:lengths[0][0]+4+lengths[0][1]].decode('utf-8')
    self.index_text=self.raw[lengths[1][0]+4:lengths[1][0]+4+lengths[1][1]]
    self.count_pos=p;self.count=struct.unpack_from('<I',self.raw,p)[0];p+=4
    self.index_start=p;self.index_end=p+16*self.count
    if self.index_end+8>len(self.raw):raise ValueError('Index extends outside data')
    self.index={}
    offset_prev=0
    for i in range(self.count):
      x,z,off,sz=struct.unpack_from('<4i',self.raw,self.index_start+16*i)
      if (x,z) in self.index:raise ValueError('Duplicate chunk coord')
      if off!=offset_prev or sz<0:raise ValueError(f'Invalid index offset at {i}')
      self.index[(x,z)]=(off,sz)
      offset_prev+=sz
    self.payload_start_marker,self.payload_size=struct.unpack_from('<2I',self.raw,self.index_end)
    self.data_start=self.index_end+8
    if self.payload_start_marker!=self.index_end or self.payload_size!=offset_prev or self.payload_size != len(self.raw)-self.data_start:
      raise ValueError(f'Chunk payload boundaries do not match: {self.payload_start_marker} {self.index_end} {self.payload_size} {offset_prev}')
 def chunk_bytes(self,x,z):
    off,sz=self.index[(x,z)];return self.raw[self.data_start+off:self.data_start+off+sz]
 def chunk_zip(self,x,z):return zipfile.ZipFile(io.BytesIO(self.chunk_bytes(x,z)))
 def slice_values(self,x,z,y):
    with self.chunk_zip(x,z) as zi:buffer=zi.read(f'y{y}.dat')
    if len(buffer)!=16397 or buffer[0]!=7:raise ValueError('Unexpected voxel slice layout')
    values=struct.unpack_from('<4096I',buffer,13)
    return buffer[:13],values
 def info(self):
    xx=[c[0] for c in self.index];zz=[c[1] for c in self.index]
    return {'world':self.name,'sha256':hashlib.sha256(self.full).hexdigest(),
      'chunk_count':self.count,'x_range':[min(xx),max(xx)],'z_range':[min(zz),max(zz)],
      'total_compressed_chunk_bytes':self.payload_size,
      'config':self.config.strip(),
      'index_text_bytes':len(self.index_text)}
 def make_voxel_test_copy(self,x,z,y,linear_index,new_id,output):
    """Save a separate TEST copy with only one voxel's lowest byte modified.
    The meaning/order of linear_index is not determined; never overwrite original.
    """
    output=pathlib.Path(output)
    if output.resolve()==self.path.resolve():raise ValueError('Refusing to overwrite original world')
    if new_id<0 or new_id>255:raise ValueError('voxel ID must fit in a byte')
    if linear_index not in range(4096):raise ValueError('linear_index must be 0..4095')
    old_chunk=self.chunk_bytes(x,z)
    with zipfile.ZipFile(io.BytesIO(old_chunk),'r') as zin:
      names=zin.namelist()
      layer=f'y{y}.dat'
      if layer not in names:raise ValueError(f'{layer} is absent')
      changed_slices=[]
      with io.BytesIO() as temp:
       with zipfile.ZipFile(temp,'w') as zout:
        for info in zin.infolist():
          b=zin.read(info.filename)
          if info.filename==layer:
            if len(b)!=16397 or b[0]!=7:raise ValueError('Slice format not recognized')
            b=bytearray(b)
            before=struct.unpack_from('<I',b,13+linear_index*4)[0]
            after=(before&0xffffff00)|new_id
            struct.pack_into('<I',b,13+linear_index*4,after)
            changed_slices.append((before,after))
          zout.writestr(info,b)
       new_chunk=temp.getvalue()
    if not changed_slices:raise RuntimeError('No slice was modified')
    # Rebuild contiguous compressed-chunk index; all untouched chunks keep exact bytes.
    data_parts=[];indexes=[];off=0
    for (cx,cz),(origoff,sz) in self.index.items():
      part=new_chunk if (cx,cz)==(x,z) else self.raw[self.data_start+origoff:self.data_start+origoff+sz]
      indexes.append(struct.pack('<4i',cx,cz,off,len(part)))
      data_parts.append(part);off+=len(part)
    prefix=self.raw[:self.index_start]
    index=prefix+b''.join(indexes)
    assert len(index)==self.index_end
    body=index+struct.pack('<2I',len(index),off)+b''.join(data_parts)
    buffer=io.BytesIO()
    with zipfile.ZipFile(buffer,'w') as output_zip:
      for info in self.zip.infolist():
        content=body if info.filename==self.name else self.zip.read(info.filename)
        output_zip.writestr(info,content)
    output.parent.mkdir(parents=True,exist_ok=True)
    output.write_bytes(self.full[:2]+buffer.getvalue())
    verify=WorldVoxelData(output)
    assert verify.chunk_bytes(x,z)==new_chunk and verify.count==self.count
    # Test the single modified 32-bit word in the selected voxel layer.
    a=verify.slice_values(x,z,y)[1][linear_index]
    assert a==changed_slices[0][1]
    return {'output':str(output),'chunk':[x,z],'y_slice':y,'linear_index':linear_index,
            'before_hex':hex(changed_slices[0][0]),'after_hex':hex(changed_slices[0][1]),
            'size_bytes':output.stat().st_size,'verified_parse':True,'game_tested':False}

def main():
 p=argparse.ArgumentParser(description=__doc__)
 p.add_argument('world_file',type=pathlib.Path)
 p.add_argument('--inspect-chunk',type=int,nargs=2,metavar=('X','Z'))
 p.add_argument('--probe-voxel',type=int,nargs=4,metavar=('X','Z','Y','LINEAR_INDEX'))
 p.add_argument('--change-to-voxel-id',type=int)
 p.add_argument('--output',type=pathlib.Path)
 a=p.parse_args();world=WorldVoxelData(a.world_file)
 print(json.dumps(world.info(),indent=2))
 if a.inspect_chunk:
  x,z=a.inspect_chunk
  with world.chunk_zip(x,z) as zi:
   print('chunk entries',zi.namelist())
   for n in zi.namelist():
    match=Y_SLICE.fullmatch(n)
    if match:
     header,vox=world.slice_values(x,z,int(match.group(1)))
     cnt=collections.Counter(v&255 for v in vox)
     print(n,'voxel IDs',cnt.most_common(10))
 if a.probe_voxel:
   x,z,y,i=a.probe_voxel
   if a.change_to_voxel_id is not None:
     if not a.output:raise SystemExit('An explicit --output path is required')
     print(json.dumps(world.make_voxel_test_copy(x,z,y,i,a.change_to_voxel_id,a.output),indent=2))
   else:
     h,values=world.slice_values(x,z,y);print('word',hex(values[i]),'voxel id candidate',values[i]&0xff)
if __name__=='__main__':main()
