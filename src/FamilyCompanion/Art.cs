using System.Drawing.Drawing2D;

namespace FamilyCompanion;

// All artwork is native GDI+. Paths use a small logical canvas, so the
// illustration and icons can be drawn at the monitor's actual scale.
internal static class Art
{
    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(2 * radius,Math.Min(r.Width,r.Height));
        if (d < 1) { path.AddRectangle(r); return path; }
        path.AddArc(r.X,r.Y,d,d,180,90);
        path.AddArc(r.Right-d,r.Y,d,d,270,90);
        path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
        path.AddArc(r.X,r.Bottom-d,d,d,90,90);
        path.CloseFigure();
        return path;
    }

    public static void Shape(Graphics g,RectangleF r,float radius,Color fill,Color? border=null)
    {
        if (r.Width<=0 || r.Height<=0) return;
        using var path=Round(r,radius);
        using var brush=new SolidBrush(fill);
        g.FillPath(brush,path);
        if (border.HasValue)
        {
            using var pen=new Pen(border.Value);
            g.DrawPath(pen,path);
        }
    }

    public static void Icon(Graphics g, string kind, RectangleF bounds, Color color)
    {
        var save=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TranslateTransform(bounds.Left,bounds.Top);
        g.ScaleTransform(bounds.Width/24f,bounds.Height/24f);
        using var p=new Pen(color,1.9f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        void Lines(params Point[] points) => g.DrawLines(p,points);
        void Box(int x,int y,int w,int h)
        {
            using var path=Round(new Rectangle(x,y,w,h),2);
            g.DrawPath(p,path);
        }
        switch (kind)
        {
            case "internet": case "site": case "web":
                g.DrawEllipse(p,2,2,20,20); g.DrawEllipse(p,8,2,8,20); g.DrawLine(p,2,12,22,12); break;
            case "app":
                Box(3,3,7,7); Box(14,3,7,7); Box(3,14,7,7); Box(14,14,7,7); break;
            case "install":
                Lines(new(12,2),new(12,15)); Lines(new(7,10),new(12,15),new(17,10));
                Lines(new(3,15),new(3,21),new(21,21),new(21,15)); break;
            case "usb":
                Box(6,9,12,13); Lines(new(8,9),new(8,2),new(16,2),new(16,9));
                g.DrawLine(p,12,5,12,6); g.DrawLine(p,10,17,14,17); break;
            case "screen":
                Box(2,3,20,14); g.DrawLine(p,8,21,16,21); g.DrawLine(p,12,17,12,21); break;
            case "message":
                Lines(new(4,4),new(20,4),new(21,5),new(21,16),new(20,17),new(10,17),
                    new(5,21),new(5,17),new(3,16),new(3,5),new(4,4));
                g.DrawLine(p,8,9,16,9); g.DrawLine(p,8,13,13,13); break;
            case "check": Lines(new(4,13),new(9,18),new(20,6)); break;
            case "lock":
                Box(5,10,14,11); g.DrawArc(p,8,3,8,9,180,180);
                g.DrawLine(p,8,7,8,10);g.DrawLine(p,16,7,16,10);g.DrawLine(p,12,14,12,17); break;
            case "plus": g.DrawLine(p,4,12,20,12);g.DrawLine(p,12,4,12,20);break;
            case "send":
                Lines(new(3,3),new(22,12),new(3,21),new(6,12),new(3,3));g.DrawLine(p,6,12,13,12);break;
            default: g.DrawEllipse(p,2,2,20,20);Lines(new(12,6),new(12,12),new(16,14));break;
        }
        g.Restore(save);
    }

    public static void Hills(Graphics g,RectangleF area)
    {
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TranslateTransform(area.X,area.Y);
        g.ScaleTransform(area.Width/340,area.Height/172);
        static Color C(int rgb) => Color.FromArgb(unchecked((int)0xff000000) | rgb);
        void Shape(int color,params Point[] pts)
        {
            using var brush=new SolidBrush(C(color));
            g.FillPolygon(brush,pts);
        }
        void Curve(int color,params Point[] points)
        {
            using var path=new GraphicsPath();
            path.AddBeziers(points);
            path.CloseFigure();
            using var b=new SolidBrush(C(color));
            g.FillPath(b,path);
        }
        void Circle(int color,int x,int y,int size)
        {
            using var b=new SolidBrush(C(color));
            g.FillEllipse(b,x,y,size,size);
        }
        void Stroke(int color,float width,params Point[] points)
        {
            using var p=new Pen(C(color),width){ StartCap=LineCap.Round,EndCap=LineCap.Round };
            g.DrawLines(p,points);
        }
        using var sun=new LinearGradientBrush(new Point(0,28),new Point(0,136),C(0xffe5a5),C(0xf49c61));
        g.FillEllipse(sun,152,29,114,114);
        for(int i=0;i<=6;i++)
        {
            var a=Math.PI*(i+1)/8;
            Point Ray(double length)=>new(209+(int)(length*Math.Cos(a)),86-(int)(length*Math.Sin(a)));
            Stroke(0xffdd91,2,Ray(66),Ray(73));
        }
        Curve(0x4b887b,new(39,172),new(88,53),new(183,124),new(253,85),new(294,66),new(319,71),new(345,76),
            new(345,110),new(345,140),new(345,179));
        Curve(0x367365,new(62,178),new(119,90),new(202,80),new(344,94),new(344,112),new(344,150),new(344,178));
        void Tree(int x,int y,int h,int color)
        {
            Stroke(0x143f3b,3,new(x,y),new(x,y-h/2));
            Curve(color,new(x,y-h),new(x-h/3,y-h/3),new(x-h/4,y-h/5),new(x,y-h/5),
                new(x+h/4,y-h/5),new(x+h/3,y-h/3),new(x,y-h));
        }
        Tree(123,133,51,0x90c9a6);Tree(276,132,79,0x184e43);Tree(296,136,53,0x78b399);
        Shape(0xe69a65,new(166,86),new(238,86),new(238,127),new(166,127));
        Shape(0xfff3d6,new(154,124),new(154,87),new(181,59),new(206,87),new(206,124));
        Shape(0xb76248,new(215,71),new(215,49),new(225,49),new(225,71));
        Shape(0x133e39,new(148,89),new(180,54),new(217,54),new(245,89),new(207,89),new(181,63),new(156,89));
        using var door=new SolidBrush(C(0xf7ad47));
        g.FillEllipse(door,171,96,19,19);g.FillRectangle(door,171,106,19,20);
        Circle(0xffd780,176,77,9); Circle(0x955e37,184,109,3);
        using var yellow=new SolidBrush(C(0xffefae));
        g.FillRectangle(yellow,214,96,15,15);
        Stroke(0xd18159,2,new(221,96),new(221,111));Stroke(0xd18159,2,new(214,103),new(229,103));
        Curve(0x9cc196,new(-4,175),new(75,120),new(163,111),new(258,135),new(280,149),new(310,166),new(343,179));
        Curve(0xffdfac,new(174,120),new(214,128),new(196,135),new(135,147),new(104,154),new(83,163),new(77,177),
            new(94,177),new(111,177),new(133,177),new(130,153),new(257,137),new(179,120));
        Curve(0x20604f,new(159,177),new(209,127),new(293,106),new(343,108),new(343,125),new(343,146),new(343,177));
        foreach(var (x,y) in new[]{(68,154),(58,159),(292,135),(281,142),(256,150),(277,138)})Circle(0xffca78,x,y,3);
        Stroke(0xb5d8c8,2,new(77,47),new(83,48),new(87,52),new(90,47),new(96,45));
        Stroke(0xb5d8c8,2,new(109,34),new(115,35),new(119,39),new(123,35),new(128,34));
        g.Restore(state);
    }
}
