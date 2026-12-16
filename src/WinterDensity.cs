using System;

namespace BDNukes
{
    // Periodic 3D density and top-down extinction. Pure managed code, baked on
    // one worker. Adjacent slices sample the same field rather than independent noise.
    internal static class WinterDensity
    {
        public const int Size = 256, Depth = 24;
        static readonly float[] lattice = Lattice();

        static float[] Lattice()
        {
            var rng = new Random(84517);
            var data = new float[128*128*32];
            for (int i = 0; i < data.Length; i++) data[i] = (float)rng.NextDouble();
            return data;
        }

        static float Smooth(float f) => f*f*(3-2*f);
        static float Mix(float a, float b, float t) => a+(b-a)*t;
        static float Sat(float x) => x < 0 ? 0 : x > 1 ? 1 : x;

        static float Noise(float x, float y, float z, int period)
        {
            x *= period; y *= period; z *= period*.32f;
            int a = (int)x, b = (int)y, c = (int)z;
            x = Smooth(x-a); y = Smooth(y-b); z = Smooth(z-c);
            int mask = period-1;
            int x0 = a & mask, x1 = (a+1) & mask;
            int y0 = (b & mask)*128, y1 = ((b+1) & mask)*128;
            int f = (c & 31)*16384, g = ((c+1) & 31)*16384;
            var v = lattice;
            return Mix(Mix(Mix(v[f+y0+x0],v[f+y0+x1],x), Mix(v[f+y1+x0],v[f+y1+x1],x),y),
                       Mix(Mix(v[g+y0+x0],v[g+y0+x1],x), Mix(v[g+y1+x0],v[g+y1+x1],x),y),z);
        }

        // Reslice the field along both horizontal axes for edge-on views.
        // Pack the radial falloff into alpha so each section needs just a quad.
        public static byte[][] Profiles(byte[][] field)
        {
            var profiles = new byte[Depth*2][];
            for (int k = 0; k < profiles.Length; ++k)
            {
                var data = profiles[k] = new byte[Size*Depth*4];
                float z = (k%Depth+.5f)*2/Depth-1;
                int row = (int)((.5f+.41f*z)*Size);
                for (int i = 0; i < Size; ++i)
                {
                    float x = (i+.5f)*2/Size-1;
                    float edge = Smooth(Sat((1-x*x-z*z)*1.4f));
                    int col = (int)((.5f+.41f*x)*Size);
                    int src = 4*(k < Depth ? row*Size+col : col*Size+row);
                    for (int j = 0; j < Depth; ++j)
                    {
                        int dst = (j*Size+i)*4;
                        var layer = field[j];
                        data[dst] = layer[src];
                        data[dst+1] = layer[src+1];
                        data[dst+2] = layer[src+2];
                        data[dst+3] = (byte)(layer[src+3]*edge);
                    }
                }
            }
            return profiles;
        }

        public static byte[][] Bake()
        {
            var pixels = new byte[Depth][];
            var light = new float[Size*Size];
            for (int k = Depth-1; k >= 0; --k)
            {
                var slice = pixels[k] = new byte[Size*Size*4];
                float h = (k+.5f)/Depth;
                for (int j = 0; j < Size; ++j)
                for (int i = 0; i < Size; ++i)
                {
                    int p = j*Size+i;
                    float u = i/(float)Size + 1, v = j/(float)Size + 1;
                    float wx = u + .12f*Noise(u,v,h,4), wy = v + .09f*Noise(v,u,h+.6f,4);
                    float mass = .36f*Noise(wx,wy,h,4) + .24f*Noise(wx,wy,h+.3f,8)
                        + .17f*Noise(wx,wy,h,16) + .11f*Noise(wx,wy,h,32)
                        + .08f*Noise(wx,wy,h,64) + .04f*Noise(wx,wy,h,128);
                    float envelope = (h-.44f)*(h-.44f);
                    float density = Smooth(Sat((mass-.359f-envelope*1.05f)*7.5f));
                    // Sample the light path at a slant so exposed edges receive
                    // direct light even beside a dense, shadowed cloud core.
                    float shade = light[j*Size+((i+2)&(Size-1))];
                    float transmitted = (float)Math.Exp(-shade*.47f);
                    float lit = Sat(.27f+.51f*transmitted+.24f*h+.38f*(.56f-density));
                    light[p] += density;
                    slice[4*p] = (byte)(255*lit);
                    slice[4*p+1] = (byte)(255*Sat(lit*1.04f));
                    slice[4*p+2] = (byte)(255*Sat(lit*1.11f));
                    slice[4*p+3] = (byte)(255*density);
                }
            }
            return pixels;
        }
    }
}
