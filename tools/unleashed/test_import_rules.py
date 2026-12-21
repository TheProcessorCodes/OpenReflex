"""Regression checks for source visibility and branching circuit conversion."""
import configparser,struct,unittest
import numpy as np
from scene_rules import hidden_models
from racing import payload

class ImportRules(unittest.TestCase):
    def test_hidden_challenges_remove_only_their_collision(self):
        c=configparser.ConfigParser();c.read_string('''[Model1]
SLT=Zone_Platform
Type=StartZone
HasCOL=True
[Model2]
SLT=HillFlag
Type=ActivitySpecific
Activity=Climb01
HasCOL=False
[Model3]
SLT=NationalMarker
Type=ActivitySpecific
Activity=Glamis National
[Model4]
SLT=CameraFlash01
[Model5]
SLT=PhysicalWall
CollisionOnly=True
''')
        hidden,collision,_=hidden_models(c)
        self.assertEqual(hidden,{'Model1','Model2','Model4','Model5'})
        self.assertEqual(collision,{'zone_platform'})
    def test_linked_circuit_and_chute_join_at_finish(self):
        def pt(x,z):return dict(centre=(x,0,z),left=(x-10,0,z),right=(x+10,0,z))
        sections={0:dict(points=[pt(-20,0),pt(0,0)],links={0:1}),1:dict(points=[pt(0,0),pt(200,0),pt(200,200)],links={0:2}),2:dict(points=[pt(200,200),pt(0,200),pt(0,0)],links={0:1})}
        class Gate:pass
        g=Gate();g.pos=(200,0,0)
        b=payload(dict(sections=sections,gates={'finish_gate':g}),np.zeros(2),lambda x,z:10,1)
        _,version,kind,n,m=struct.unpack_from('<4s4I',b)
        p=np.frombuffer(b,dtype='<f4',offset=100).reshape(-1,8)
        self.assertEqual((version,kind),(3,1));np.testing.assert_allclose(p[0],p[n-1]);np.testing.assert_allclose(p[0],p[-1]);self.assertGreater(m,2)
        self.assertTrue(np.all(np.linalg.norm(np.diff(p[:n,:3],axis=0),axis=1)<=10.01))
        self.assertEqual(len(b),100+32*(n+m))   # no forks: no trailer
    def test_line_between_authored_edges_and_forks(self):
        # the centre sits 6 ft off the edges' middle; section 1 forks: link 0 (lowest) to 2, link 1 to 3, both rejoin at 4
        def pt(x,z):return dict(centre=(x,0,z+6),left=(x,0,z-20),right=(x,0,z+20))
        sections={0:dict(points=[pt(0,0),pt(100,0)],links={0:1}),1:dict(points=[pt(100,0),pt(200,0)],links={1:3,0:2}),
                  2:dict(points=[pt(200,0),pt(300,0)],links={0:4}),3:dict(points=[pt(200,0),pt(250,-80),pt(300,0)],links={0:4}),
                  4:dict(points=[pt(300,0),pt(300,300),pt(0,300),pt(0,0)],links={0:0})}
        class Gate:pass
        g=Gate();g.pos=(0,0,0)
        b=payload(dict(sections=sections,gates={'finish_gate':g,'start_gate':g}),np.zeros(2),lambda x,z:0,1)   # supercross: no margin
        _,version,kind,n,m=struct.unpack_from('<4s4I',b)
        p=np.frombuffer(b,dtype='<f4',offset=100,count=8*(n+m)).reshape(-1,8)
        np.testing.assert_allclose(np.hypot(p[:n,5]-p[:n,3],p[:n,6]-p[:n,4]),40,atol=1e-3);np.testing.assert_allclose((p[:n,3:5]+p[:n,5:7])/2,p[:n,[0,2]],atol=1e-3)   # the authored edge points, the line midway
        h=(p[:n,0]%300)!=0;self.assertTrue(h.any() and np.all(p[:n][h,2]%300==0))
        at=100+32*(n+m);B,leave,join,c=struct.unpack_from('<4I',b,at)
        q=np.frombuffer(b,dtype='<f4',offset=at+16,count=8*c).reshape(-1,8)
        self.assertEqual(B,1);self.assertEqual(len(b),at+16+32*c)
        np.testing.assert_array_equal(q[0],p[leave]);np.testing.assert_array_equal(q[-1],p[join])
        np.testing.assert_allclose(p[leave,[0,2]],(200,0));np.testing.assert_allclose(p[join,[0,2]],(300,0));self.assertLess(q[:,2].min(),-70)
    def test_left_edge_is_reflex_left(self):
        # a square ridden +x, +z, -x, -z whose source 'left' is on the rider's right: written swapped, left = (-forward.z, forward.x)
        def side(x,z,fx,fz):return dict(centre=(x,0,z),left=(x+fz*10,0,z-fx*10),right=(x-fz*10,0,z+fx*10))
        pts=[side(0,0,1,0),side(150,0,1,0),side(300,150,0,1),side(150,300,-1,0),side(0,150,0,-1),side(0,0,1,0)]
        class Gate:pass
        g=Gate();g.pos=(0,0,0)
        b=payload(dict(sections={0:dict(points=pts,links={0:0})},gates={'finish_gate':g,'start_gate':g}),np.zeros(2),lambda x,z:0,1)
        p=np.frombuffer(b,dtype='<f4',offset=100,count=8*2).reshape(-1,8)
        np.testing.assert_allclose(p[0,3:7],(0,10,0,-10),atol=1e-3)
    def test_chute_holds_the_grid_when_the_start_is_the_finish(self):
        # start trigger = finish line at (0, 0): the chute is the whole lap from the line; a gate bar 5 ft before the line puts the
        # riders (behind it) outside that chute, so it starts 50 ft behind the bar instead; a bar 40 ft past the line keeps the lap
        def pt(x,z):return dict(centre=(x,0,z),left=(x,0,z-20),right=(x,0,z+20)) if z==0 else dict(centre=(x,0,z),left=(x,0,z+20),right=(x,0,z-20))
        loop=[pt(0,0),pt(120,0),pt(240,0),pt(240,300),pt(-240,300),pt(-240,0),pt(-120,0),pt(0,0)]
        class Gate:pass
        g=Gate();g.pos=(0,0,0)
        course=dict(sections={0:dict(points=loop,links={0:0})},gates={'finish_gate':g,'start_gate':g})
        def lead(bar):
            b=payload(course,np.zeros(2),lambda x,z:0,1,bar=bar);_,_,_,n,m=struct.unpack_from('<4s4I',b)
            return np.frombuffer(b,dtype='<f4',offset=100,count=8*(n+m)).reshape(-1,8)[n:],n
        p,n=lead((-5.0,0.0))
        np.testing.assert_allclose(p[0,[0,2]],(-55,0),atol=1e-3);np.testing.assert_allclose(p[-1,[0,2]],(0,0),atol=1e-3);self.assertLess(len(p),10)
        p,n=lead((40.0,0.0));self.assertEqual(len(p),n)   # the whole lap from the line, as before
        p,n=lead(None);self.assertEqual(len(p),n)
    def test_open_route_is_not_silently_closed(self):
        p=lambda x:dict(centre=(x,0,0),left=(x,0,-10),right=(x,0,10))
        with self.assertRaisesRegex(ValueError,'point-to-point'):
            payload(dict(sections={0:dict(points=[p(0),p(200)],links={})}),np.zeros(2),lambda x,z:0)
if __name__=='__main__':unittest.main()
