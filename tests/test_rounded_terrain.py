import sys, unittest,math
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))
import rounded_terrain as r

class RoundedTerrainTests(unittest.TestCase):
    def textures(self):
        from PIL import Image
        images=[Image.new('RGBA',(16,16)) for _ in range(4)]
        for g,texture in enumerate(images):
            for y in range(16):
                for x in range(16):texture.putpixel((x,y),(g*50+(x+y)%3*3,g*30+20+(x+y)%3*3,40+(x+y)%3*3,255))
        return images
    def test_all_patterns_unique(self):
        self.assertEqual({r.pattern(a,b,c,d) for a in range(4) for b in range(4) for c in range(4) for d in range(4)},set(range(256)))
    def test_isolated_center_has_round_corners(self):
        code=r.pattern(1,0,0,0)
        self.assertGreater(r.weights(code,.49,0)[1],r.weights(code,.49,0)[0])
        self.assertLess(r.weights(code,.49,.49)[1],r.weights(code,.49,.49)[0])
    def test_isolated_patch_is_nearly_circular(self):
        code=r.pattern(1,0,0,0)
        for angle in (0,math.pi/12,math.pi/6,math.pi/4):
            low,high=0.,.7
            for _ in range(30):
                radius=(low+high)/2
                scores=r.weights(code,radius*math.cos(angle),radius*math.sin(angle))
                if scores[1]>scores[0]:low=radius
                else:high=radius
            self.assertAlmostEqual((low+high)/2,.5,delta=.025)
    def test_homogeneous_quarters_preserve_texture_phase(self):
        from PIL import Image
        textures=[Image.new('RGBA',(16,16)) for _ in range(4)]
        for g,texture in enumerate(textures):
            for y in range(16):
                for x in range(16):texture.putpixel((x,y),(x,y,g,255))
        for g in range(4):
            for q in range(4):
                for x,y in ((0,0),(3,5),(7,7)):
                    self.assertEqual(r.quarter_color(r.pattern(g,g,g,g),x,y,textures,q),(7-x if q%2==0 else 8+x,7-y if q//2==0 else 8+y,g,255))
    def test_crisp_quarters_use_only_source_palette(self):
        textures=self.textures();palettes=r.source_palettes(textures);allowed=set().union(*map(set,palettes))
        for q in range(4):
            for code in range(256):
                for y in range(8):
                    for x in range(8):self.assertIn(r.quarter_color(code,x,y,textures,q,palettes),allowed)
    def test_dark_lip_and_sparse_grass_tips(self):
        textures=self.textures();palettes=r.source_palettes(textures);lips=tips=0
        for q in range(4):
            for y in range(8):
                for x in range(8):
                    lips+=r.quarter_color(r.pattern(1,0,1,0),x,y,textures,q,palettes)==palettes[2][0]
                    tips+=r.quarter_color(r.pattern(0,1,0,1),x,y,textures,q,palettes) in palettes[1]
        self.assertGreater(lips,0);self.assertGreater(tips,0);self.assertLess(tips,32)
    def test_full_tiles_preserve_native_border_and_palette(self):
        textures=self.textures();palettes=r.source_palettes(textures)
        for g in range(4):
            variants=[r.full_variant(textures[g],palettes[g],g,v)for v in range(4)]
            self.assertEqual(len({im.tobytes()for im in variants}),4)
            for image in variants:self.assert_border_palette(textures[g],image,palettes[g])
        for _,kind in r.EXTRA_SKINS:
            variants=[r.extra_variant(textures[0],palettes[0],kind,v)for v in range(2)]
            self.assertNotEqual(variants[0].tobytes(),variants[1].tobytes())
            for image in variants:self.assert_border_palette(textures[0],image,palettes[0])
    def assert_border_palette(self,source,image,palette):
        self.assertTrue({image.getpixel((x,y))for y in range(16)for x in range(16)}<=set(palette))
        for p in range(16):
            for x,y in ((p,0),(p,15),(0,p),(15,p)):self.assertEqual(image.getpixel((x,y)),source.getpixel((x,y)))
    def test_diagonal_changes_inner_corner(self):
        self.assertNotEqual(r.weights(r.pattern(1,1,1,0),.5,.5),r.weights(r.pattern(1,1,1,1),.5,.5))
    def test_shared_edge_weights_are_identical(self):
        for a in range(4):
            for b in range(4):
                for c in range(4):
                    for d in range(4):
                        self.assertEqual(r.weights(r.pattern(a,b,c,d),.5,.3),r.weights(r.pattern(b,a,d,c),.5,.3))
    def test_canonical_materials(self):
        self.assertEqual([r.ground(x) for x in r.GROUND_IDS],[0,1,2,3])
        self.assertEqual(r.ground(218),1)
        self.assertEqual(r.ground(60),1)
        for tile in (9,112,170,217,251,29,166,255): self.assertEqual(r.ground(tile),-1)

if __name__=='__main__': unittest.main()
