using System.Numerics;
using RaceForge.Studio.Formats;
using Silk.NET.OpenGL;

namespace RaceForge.Studio.Views;

/// <summary>Paint drawn on the model, shapes drawn in 3D, and the brush ring under the pointer.</summary>
public sealed partial class ModelViewport
{
    // Above the part textures (units 1 to 10); OpenGL 3.3 gives a fragment shader at least 16 units.
    private const int PaintColorUnit = 14;
    private const int PaintMaterialUnit = 15;

    private PaintSurface? _paint;
    private float[]? _pendingCells;
    private float[]? _pendingSides;
    private bool _showPaint = true;
    private int _paintStamp = -1;
    private int _paintFullStamp = -1;
    private bool _paintSmooth = true;
    private uint _paintColorGl;
    private uint _paintMaterialGl;
    private bool _paintReady;
    private int _paintLoc;
    private int _paintTexLoc;
    private int _paintMatLoc;
    private int _paintPadLoc;

    private uint _extraProgram;
    private int _extraMvp;
    private int _extraModel;
    private int _extraWorld;
    private int _extraLight;
    private int _extraEye;
    private uint _extraVao;
    private uint _extraVbo;
    private uint _extraEbo;
    private int _extraIndexCount;
    private float[]? _pendingExtraVertices;
    private uint[]? _pendingExtraIndices;
    private bool _extraPending;
    private bool _extraBlend;

    private uint _ringVao;
    private uint _ringVbo;
    private int _ringVertexCount;
    private bool _ringPending;
    private bool _ringShown;
    private Vector3 _ringCenter;
    private Vector3 _ringNormal = Vector3.UnitZ;
    private float _ringRadius;

    public void SetPaint(PaintSurface? surface, float[]? vertexCells, float[]? vertexSides, bool show)
    {
        if (!ReferenceEquals(_paint, surface))
        {
            _paint = surface;
            _paintStamp = -1;
            _paintFullStamp = -1;
        }
        _showPaint = show;
        if (!ReferenceEquals(_pendingCells, vertexCells) || !ReferenceEquals(_pendingSides, vertexSides))
        {
            _pendingCells = vertexCells;
            _pendingSides = vertexSides;
            _pending = true;
        }
        RequestNextFrameRendering();
    }

    public void SetExtras(float[] vertices, uint[] indices)
    {
        _pendingExtraVertices = vertices;
        _pendingExtraIndices = indices;
        _extraPending = true;
        RequestNextFrameRendering();
    }

    public void SetBrushRing(bool show, Vector3 center, Vector3 normal, float radius)
    {
        if (!show && !_ringShown)
            return;
        _ringShown = show;
        _ringCenter = center;
        _ringNormal = normal.LengthSquared() < 1e-8f ? Vector3.UnitZ : Vector3.Normalize(normal);
        _ringRadius = radius;
        _ringPending = true;
        RequestNextFrameRendering();
    }

    private void FindPaintUniforms(GL gl)
    {
        _paintLoc = gl.GetUniformLocation(_program, "uPaint");
        _paintTexLoc = gl.GetUniformLocation(_program, "uPaintTex");
        _paintMatLoc = gl.GetUniformLocation(_program, "uPaintMat");
        _paintPadLoc = gl.GetUniformLocation(_program, "uPaintPad");
    }

    private unsafe void UploadPaint(GL gl)
    {
        var paint = _paint;
        if (paint is null)
        {
            _paintReady = false;
            return;
        }
        if (paint.Stamp == _paintStamp && paint.Smooth == _paintSmooth && _paintColorGl != 0)
            return;
        var full = paint.FullStamp != _paintFullStamp || _paintColorGl == 0;
        if (_paintColorGl == 0)
        {
            _paintColorGl = gl.GenTexture();
            _paintMaterialGl = gl.GenTexture();
        }
        var width = paint.Width;
        var height = paint.Height;
        var minY = full ? 0 : Math.Max(0, paint.DirtyMinY);
        var maxY = full ? height - 1 : Math.Min(height - 1, paint.DirtyMaxY);
        var filter = (int)(paint.Smooth ? GLEnum.Linear : GLEnum.Nearest);
        gl.PixelStore(GLEnum.UnpackAlignment, 1);
        for (var pass = 0; pass < 2; pass++)
        {
            gl.ActiveTexture(GLEnum.Texture0 + (pass == 0 ? PaintColorUnit : PaintMaterialUnit));
            gl.BindTexture(GLEnum.Texture2D, pass == 0 ? _paintColorGl : _paintMaterialGl);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, filter);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, filter);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.ClampToEdge);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.ClampToEdge);
            if (maxY < minY)
                continue;
            var rows = maxY - minY + 1;
            var source = pass == 0 ? paint.Color : paint.Material;
            var block = new byte[rows * width * 4];
            Array.Copy(source, minY * width * 4, block, 0, block.Length);
            if (pass == 0)
            {
                // Color is uploaded multiplied by its alpha, so smooth filtering does not darken painted edges.
                for (var o = 0; o < block.Length; o += 4)
                {
                    var alpha = block[o + 3];
                    if (alpha == 255)
                        continue;
                    block[o] = (byte)(block[o] * alpha / 255);
                    block[o + 1] = (byte)(block[o + 1] * alpha / 255);
                    block[o + 2] = (byte)(block[o + 2] * alpha / 255);
                }
            }
            fixed (byte* pixels = block)
            {
                if (full)
                    gl.TexImage2D(GLEnum.Texture2D, 0, (int)GLEnum.Rgba, (uint)width, (uint)height, 0, GLEnum.Rgba, GLEnum.UnsignedByte, pixels);
                else
                    gl.TexSubImage2D(GLEnum.Texture2D, 0, 0, minY, (uint)width, (uint)rows, GLEnum.Rgba, GLEnum.UnsignedByte, pixels);
            }
        }
        gl.ActiveTexture(GLEnum.Texture0);
        paint.ClearDirty();
        _paintStamp = paint.Stamp;
        _paintFullStamp = paint.FullStamp;
        _paintSmooth = paint.Smooth;
        _paintReady = true;
    }

    private void BindPaint(GL gl, bool forMesh)
    {
        var on = forMesh && _paintReady && _showPaint && _paint is not null;
        gl.Uniform1(_paintLoc, on ? 1 : 0);
        gl.Uniform1(_paintTexLoc, PaintColorUnit);
        gl.Uniform1(_paintMatLoc, PaintMaterialUnit);
        if (!on)
            return;
        gl.Uniform1(_paintPadLoc, 0.5f / _paint!.CellSize);
        gl.ActiveTexture(GLEnum.Texture0 + PaintColorUnit);
        gl.BindTexture(GLEnum.Texture2D, _paintColorGl);
        gl.ActiveTexture(GLEnum.Texture0 + PaintMaterialUnit);
        gl.BindTexture(GLEnum.Texture2D, _paintMaterialGl);
        gl.ActiveTexture(GLEnum.Texture0);
    }

    private string? LinkExtras(string header)
    {
        var gl = _gl!;
        var vertex = header + """
            layout(location = 0) in vec3 aPos;
            layout(location = 1) in vec3 aNormal;
            layout(location = 2) in vec4 aColor;
            layout(location = 3) in vec2 aMat;
            uniform mat4 uMvp;
            uniform mat4 uModel;
            uniform mat4 uWorld;
            out vec3 vNormal;
            out vec3 vWorld;
            out vec4 vColor;
            out vec2 vMat;
            void main() {
                gl_Position = uMvp * vec4(aPos, 1.0);
                vNormal = mat3(uModel) * aNormal;
                vWorld = (uWorld * vec4(aPos, 1.0)).xyz;
                vColor = aColor;
                vMat = aMat;
            }
            """;
        var fragment = header + """
            in vec3 vNormal;
            in vec3 vWorld;
            in vec4 vColor;
            in vec2 vMat;
            uniform vec3 uLight;
            uniform vec3 uEye;
            out vec4 fragColor;
            void main() {
                vec3 n = normalize(vNormal);
                if (!gl_FrontFacing)
                    n = -n;
                vec3 v = normalize(uEye - vWorld);
                vec3 key = normalize(uLight);
                float lit = max(dot(n, key), 0.0);
                float fill = max(dot(n, normalize(vec3(-key.x, -key.y, 0.35))), 0.0);
                vec3 sky = mix(vec3(0.34, 0.33, 0.37), vec3(0.60, 0.63, 0.70), n.z * 0.5 + 0.5);
                vec3 light = sky + lit * vec3(0.60, 0.56, 0.50) + fill * vec3(0.10, 0.13, 0.20);
                float rim = pow(1.0 - max(dot(n, v), 0.0), 3.0);
                vec3 base = vColor.rgb;
                vec3 shaded = base * light + rim * vec3(0.10, 0.13, 0.20);
                vec3 h = normalize(key + v);
                float spec = pow(max(dot(n, h), 0.0), 40.0);
                float up = reflect(-v, n).z * 0.5 + 0.5;
                vec3 env = mix(vec3(0.16, 0.17, 0.22), vec3(0.95, 0.97, 1.05), smoothstep(0.15, 0.9, up));
                vec3 metal = base * (env * 0.95 + lit * 0.35) + spec * (base * 0.9 + vec3(0.35));
                shaded = mix(shaded, metal, vMat.x);
                shaded = mix(shaded, base, vMat.y) + base * vMat.y * 0.7;
                fragColor = vec4(shaded, vColor.a);
            }
            """;
        var vs = Compile(GLEnum.VertexShader, vertex);
        if (vs.Error is not null)
            return vs.Error;
        var fs = Compile(GLEnum.FragmentShader, fragment);
        if (fs.Error is not null)
            return fs.Error;
        _extraProgram = gl.CreateProgram();
        gl.AttachShader(_extraProgram, vs.Shader);
        gl.AttachShader(_extraProgram, fs.Shader);
        gl.LinkProgram(_extraProgram);
        gl.GetProgram(_extraProgram, GLEnum.LinkStatus, out int linked);
        gl.DeleteShader(vs.Shader);
        gl.DeleteShader(fs.Shader);
        if (linked == 0)
        {
            gl.GetProgramInfoLog(_extraProgram, out string log);
            gl.DeleteProgram(_extraProgram);
            _extraProgram = 0;
            return "The 3D drawing shader did not link. " + log;
        }
        _extraMvp = gl.GetUniformLocation(_extraProgram, "uMvp");
        _extraModel = gl.GetUniformLocation(_extraProgram, "uModel");
        _extraWorld = gl.GetUniformLocation(_extraProgram, "uWorld");
        _extraLight = gl.GetUniformLocation(_extraProgram, "uLight");
        _extraEye = gl.GetUniformLocation(_extraProgram, "uEye");
        return null;
    }

    private unsafe void UploadExtras(GL gl)
    {
        if (!_extraPending)
            return;
        _extraPending = false;
        var vertices = _pendingExtraVertices;
        var indices = _pendingExtraIndices;
        if (vertices is null || indices is null || indices.Length < 3 || vertices.Length < StrokeMesh.VertexFloats * 3)
        {
            _extraIndexCount = 0;
            return;
        }
        if (_extraVao == 0)
        {
            _extraVao = gl.GenVertexArray();
            _extraVbo = gl.GenBuffer();
            _extraEbo = gl.GenBuffer();
        }
        gl.BindVertexArray(_extraVao);
        gl.BindBuffer(GLEnum.ArrayBuffer, _extraVbo);
        gl.BufferData<float>(GLEnum.ArrayBuffer, vertices, GLEnum.DynamicDraw);
        gl.BindBuffer(GLEnum.ElementArrayBuffer, _extraEbo);
        gl.BufferData<uint>(GLEnum.ElementArrayBuffer, indices, GLEnum.DynamicDraw);
        var stride = (uint)(StrokeMesh.VertexFloats * sizeof(float));
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, GLEnum.Float, false, stride, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 3, GLEnum.Float, false, stride, (void*)(3 * sizeof(float)));
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 4, GLEnum.Float, false, stride, (void*)(6 * sizeof(float)));
        gl.EnableVertexAttribArray(3);
        gl.VertexAttribPointer(3, 2, GLEnum.Float, false, stride, (void*)(10 * sizeof(float)));
        _extraIndexCount = indices.Length;
        _extraBlend = false;
        for (var o = 9; o < vertices.Length; o += StrokeMesh.VertexFloats)
        {
            if (vertices[o] < 0.995f)
            {
                _extraBlend = true;
                break;
            }
        }
    }

    private unsafe void DrawExtras(GL gl, Matrix4x4 viewProjection, Vector3 eye, Vector3 key)
    {
        if (_extraProgram == 0 || _extraIndexCount == 0 || !_drawMesh || !_showPaint)
            return;
        gl.UseProgram(_extraProgram);
        UniformMat(_extraMvp, _modelMatrix * viewProjection);
        UniformMat(_extraModel, MeshEdit.NormalMatrix(_modelMatrix));
        UniformMat(_extraWorld, _modelMatrix);
        gl.Uniform3(_extraLight, key.X, key.Y, key.Z);
        gl.Uniform3(_extraEye, eye.X, eye.Y, eye.Z);
        gl.Disable(GLEnum.CullFace);
        if (_extraBlend)
        {
            gl.Enable(GLEnum.Blend);
            gl.BlendFunc(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha);
        }
        gl.BindVertexArray(_extraVao);
        gl.DrawElements(GLEnum.Triangles, (uint)_extraIndexCount, GLEnum.UnsignedInt, (void*)0);
        if (_extraBlend)
            gl.Disable(GLEnum.Blend);
        gl.UseProgram(_program);
    }

    private unsafe void DrawBrushRing(GL gl, Matrix4x4 viewProjection, int width, int height)
    {
        if (_lineProgram == 0)
            return;
        if (_ringPending)
        {
            _ringPending = false;
            if (!_ringShown || _ringRadius <= 0)
                _ringVertexCount = 0;
            else
            {
                const int segments = 40;
                var helper = MathF.Abs(_ringNormal.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
                var u = Vector3.Normalize(Vector3.Cross(helper, _ringNormal));
                var v = Vector3.Cross(_ringNormal, u);
                var quads = new float[segments * 6 * 7];
                var n = 0;
                void Put(Vector3 from, Vector3 to, float side)
                {
                    quads[n++] = from.X; quads[n++] = from.Y; quads[n++] = from.Z;
                    quads[n++] = to.X; quads[n++] = to.Y; quads[n++] = to.Z;
                    quads[n++] = side;
                }
                for (var i = 0; i < segments; i++)
                {
                    var a0 = i * MathF.Tau / segments;
                    var a1 = (i + 1) * MathF.Tau / segments;
                    var a = _ringCenter + (u * MathF.Cos(a0) + v * MathF.Sin(a0)) * _ringRadius;
                    var b = _ringCenter + (u * MathF.Cos(a1) + v * MathF.Sin(a1)) * _ringRadius;
                    Put(a, b, 1f); Put(a, b, -1f); Put(b, a, -1f);
                    Put(b, a, -1f); Put(a, b, -1f); Put(b, a, 1f);
                }
                if (_ringVao == 0)
                {
                    _ringVao = gl.GenVertexArray();
                    _ringVbo = gl.GenBuffer();
                }
                gl.BindVertexArray(_ringVao);
                gl.BindBuffer(GLEnum.ArrayBuffer, _ringVbo);
                gl.BufferData<float>(GLEnum.ArrayBuffer, quads, GLEnum.DynamicDraw);
                var stride = (uint)(7 * sizeof(float));
                gl.EnableVertexAttribArray(0);
                gl.VertexAttribPointer(0, 3, GLEnum.Float, false, stride, (void*)0);
                gl.EnableVertexAttribArray(1);
                gl.VertexAttribPointer(1, 3, GLEnum.Float, false, stride, (void*)(3 * sizeof(float)));
                gl.EnableVertexAttribArray(2);
                gl.VertexAttribPointer(2, 1, GLEnum.Float, false, stride, (void*)(6 * sizeof(float)));
                _ringVertexCount = segments * 6;
            }
        }
        if (_ringVertexCount == 0)
            return;
        gl.Disable(GLEnum.DepthTest);
        gl.UseProgram(_lineProgram);
        UniformMat(_lineMvp, _modelMatrix * viewProjection);
        gl.Uniform2(_lineView, (float)width, (float)height);
        gl.Uniform1(_linePoint, 0);
        gl.BindVertexArray(_ringVao);
        gl.Uniform1(_lineWidthLoc, 4f);
        gl.Uniform3(_lineColor, 0.04f, 0.05f, 0.08f);
        gl.DrawArrays(GLEnum.Triangles, 0, (uint)_ringVertexCount);
        gl.Uniform1(_lineWidthLoc, 1.8f);
        gl.Uniform3(_lineColor, 1f, 0.95f, 0.82f);
        gl.DrawArrays(GLEnum.Triangles, 0, (uint)_ringVertexCount);
        gl.Enable(GLEnum.DepthTest);
        gl.UseProgram(_program);
    }

    private void DeletePaintResources(GL gl)
    {
        if (_paintColorGl != 0)
            gl.DeleteTexture(_paintColorGl);
        if (_paintMaterialGl != 0)
            gl.DeleteTexture(_paintMaterialGl);
        _paintColorGl = _paintMaterialGl = 0;
        _paintReady = false;
        _paintStamp = -1;
        _paintFullStamp = -1;
        if (_extraVbo != 0)
            gl.DeleteBuffer(_extraVbo);
        if (_extraEbo != 0)
            gl.DeleteBuffer(_extraEbo);
        if (_extraVao != 0)
            gl.DeleteVertexArray(_extraVao);
        _extraVao = _extraVbo = _extraEbo = 0;
        _extraIndexCount = 0;
        _extraPending = _pendingExtraVertices is not null;
        if (_extraProgram != 0)
            gl.DeleteProgram(_extraProgram);
        _extraProgram = 0;
        if (_ringVbo != 0)
            gl.DeleteBuffer(_ringVbo);
        if (_ringVao != 0)
            gl.DeleteVertexArray(_ringVao);
        _ringVao = _ringVbo = 0;
        _ringVertexCount = 0;
        _ringPending = true;
    }
}
