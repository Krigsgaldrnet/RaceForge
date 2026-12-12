using System.Numerics;
using Avalonia;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using RaceForge.Studio.Formats;
using Silk.NET.OpenGL;

namespace RaceForge.Studio.Views;

public sealed partial class ModelViewport : OpenGlControlBase
{
    private GL? _gl;
    private uint _program;
    private uint _lineProgram;
    private int _lineMvp;
    private int _lineView;
    private int _lineWidthLoc;
    private int _lineColor;
    private int _linePoint;
    private uint _backProgram;
    private uint _backVao;
    private int _worldLoc;
    private int _eyeLoc;
    private int _fadeLoc;
    private int _seeThroughLoc;
    private int _fadeCenterLoc;
    private bool _es;
    private int _gridMinor;
    private int _gridMajor;
    private float _gridExtent = 8f;
    private uint _jointVao;
    private uint _jointVbo;
    private int _jointCount;
    private int _mvpLoc;
    private int _modelLoc;
    private int _colorLoc;
    private int _lightLoc;
    private int _litLoc;
    private int _useTexLoc;
    private int _texLoc;
    private uint _texture;
    private bool _hasTexture;
    private readonly uint[] _partGl = new uint[M2Materials.MaxPartTextures];
    private readonly int[] _partLoc = new int[M2Materials.MaxPartTextures];
    private int _partCount;
    private IReadOnlyList<PartTexture> _pendingParts = [];
    private float[]? _pendingSlots;
    private int _textureStamp = -1;
    private bool _partsPending;
    private uint _meshVao;
    private uint _meshVbo;
    private uint _meshEbo;
    private uint _edgeEbo;
    private int _meshIndexCount;
    private int _pointCount;
    private int _edgeIndexCount;
    private uint _gridVao;
    private uint _gridVbo;
    private int _gridVertexCount;
    private bool _wireframe;
    private bool _showTriangles = true;
    private bool _drawMesh = true;
    private float[]? _hitPositions;
    private uint[]? _hitIndices;
    private float[]? _skeletonPending;
    private int _skeletonStamp = -1;
    private uint _skeletonVao;
    private uint _skeletonVbo;
    private int _skeletonVertexCount;
    private Matrix4x4 _modelMatrix = Matrix4x4.Identity;
    private readonly Dictionary<string, SlotGpu> _slotGpu = new(StringComparer.Ordinal);
    private ModelMesh? _shown;
    private float[]? _pendingPositions;
    private int _poseStamp = -1;
    private object? _gridFor;
    private int _geosetStamp = -1;
    private float[]? _pendingNormals;
    private float[]? _pendingUvs;
    private uint[]? _pendingIndices;
    private DecodedTexture? _pendingTexture;
    private bool _texturePending;
    private bool _pending;
    private bool _frameOnUpload = true;

    /// <summary>The next model that replaces this one keeps the camera where it is (a seam step writes a new body of the same size).</summary>
    public bool KeepViewOnNextMesh { get; set; }
    private Vector3 _target;
    private float _yaw = 0.8f;
    private float _pitch = 0.3f;
    private float _distance = 6f;
    private Drag _drag;
    private Point _last;
    private string _deviceStatus = "The OpenGL view has not initialized yet.";

    public event Action? DeviceStatusChanged;

    public string DeviceStatus
    {
        get => _deviceStatus;
        private set
        {
            if (_deviceStatus == value)
                return;
            _deviceStatus = value;
            DeviceStatusChanged?.Invoke();
        }
    }

    public ModelViewport()
    {
        Focusable = true;
    }

    public float CameraDistance => _distance;

    public void SetMesh(ModelMesh? mesh, bool wireframe, Matrix4x4 model, bool visible, IReadOnlyList<SlotDraw> slots, DecodedTexture? texture, float[]? drawPositions = null, float[]? drawNormals = null, int poseStamp = 0, uint[]? drawIndices = null, int geosetStamp = 0, bool showTriangles = true, float[]? skeletonLines = null, int skeletonStamp = 0, IReadOnlyList<PartTexture>? partTextures = null, float[]? vertexSlots = null, int textureStamp = 0)
    {
        var meshChanged = !ReferenceEquals(_shown, mesh);
        var shownBefore = _shown is not null;
        var parts = partTextures ?? [];
        var slotsChanged = textureStamp != _textureStamp || !ReferenceEquals(_pendingSlots, vertexSlots);
        if (slotsChanged || parts.Count != _pendingParts.Count)
        {
            _pendingParts = parts;
            _partsPending = true;
        }
        _textureStamp = textureStamp;
        var poseChanged = poseStamp != _poseStamp;
        var textureChanged = !ReferenceEquals(_pendingTexture, texture) || _texturePending;
        _shown = mesh;
        _wireframe = wireframe;
        _showTriangles = showTriangles;
        _modelMatrix = model;
        _hitPositions = mesh is null ? null : drawPositions ?? mesh.Positions;
        _hitIndices = mesh is null ? null : drawIndices ?? mesh.Indices;
        if (skeletonStamp != _skeletonStamp || skeletonLines != _skeletonPending)
        {
            _skeletonPending = skeletonLines;
            _skeletonStamp = skeletonStamp;
            _pending = true;
        }
        _drawMesh = visible && mesh is not null;
        if (textureChanged)
        {
            _pendingTexture = texture;
            _texturePending = true;
            _pending = true;
        }
        if (mesh is null)
        {
            _pendingPositions = null;
            _pendingNormals = null;
            _pendingUvs = null;
            _pendingIndices = null;
            _pending = true;
        }
        else if (meshChanged || poseChanged || slotsChanged || geosetStamp != _geosetStamp)
        {
            _pendingSlots = vertexSlots;
            _pendingPositions = drawPositions ?? mesh.Positions;
            _pendingNormals = drawNormals ?? mesh.Normals;
            _poseStamp = poseStamp;
            if (meshChanged || geosetStamp != _geosetStamp)
            {
                _pendingIndices = drawIndices ?? mesh.Indices;
                if (meshChanged)
                {
                    _pendingUvs = mesh.Uvs;
                    _frameOnUpload = !(KeepViewOnNextMesh && shownBefore);
                    KeepViewOnNextMesh = false;
                }
                _geosetStamp = geosetStamp;
            }
            _pending = true;
        }
        SyncSlots(slots);
        RequestNextFrameRendering();
    }

    public void Frame()
    {
        _frameOnUpload = true;
        _pending = true;
        RequestNextFrameRendering();
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        _gl = GL.GetApi(name => gl.GetProcAddress(name));
        var version = _gl.GetStringS(GLEnum.Version) ?? "unknown";
        var es = version.Contains("OpenGL ES", StringComparison.OrdinalIgnoreCase);
        _es = es;
        var header = es
            ? "#version 300 es\nprecision highp float;\nprecision highp int;\n"
            : "#version 330 core\n";
        var vertex = header + """
            layout(location = 0) in vec3 aPos;
            layout(location = 1) in vec3 aNormal;
            layout(location = 2) in vec2 aUv;
            layout(location = 3) in vec2 aPart;
            layout(location = 4) in float aCell;
            layout(location = 5) in float aSide;
            uniform mat4 uMvp;
            uniform mat4 uModel;
            uniform mat4 uWorld;
            out vec3 vNormal;
            out vec3 vWorld;
            out vec2 vUv;
            out vec2 vPart;
            out float vCell;
            out float vSide;
            void main() {
                vPart = aPart;
                vCell = aCell;
                vSide = aSide;
                gl_Position = uMvp * vec4(aPos, 1.0);
                gl_PointSize = 4.0;
                vNormal = mat3(uModel) * aNormal;
                vWorld = (uWorld * vec4(aPos, 1.0)).xyz;
                vUv = aUv;
            }
            """;
        var fragment = header + """
            in vec3 vNormal;
            in vec3 vWorld;
            in vec2 vUv;
            in vec2 vPart;
            in float vCell;
            in float vSide;
            uniform int uPaint;
            uniform sampler2D uPaintTex;
            uniform sampler2D uPaintMat;
            uniform float uPaintPad;
            uniform vec3 uColor;
            uniform vec3 uLight;
            uniform vec3 uEye;
            uniform int uLit;
            uniform int uTextured;
            uniform sampler2D uTex;
            uniform sampler2D uPart0;
            uniform sampler2D uPart1;
            uniform sampler2D uPart2;
            uniform sampler2D uPart3;
            uniform sampler2D uPart4;
            uniform sampler2D uPart5;
            uniform sampler2D uPart6;
            uniform sampler2D uPart7;
            uniform sampler2D uPart8;
            uniform sampler2D uPart9;
            uniform float uFade;
            uniform vec3 uFadeCenter;
            uniform float uSeeThrough;
            out vec4 fragColor;
            void main() {
                vec3 color = uColor;
                if (uTextured == 1) {
                    vec4 sampled = texture(uTex, vUv);
                    if (sampled.a < 0.5)
                        discard;
                    color = sampled.rgb;
                }
                if (uTextured == 3) {
                    // A spell effect: its texture is light added on top, so black stays see-through.
                    vec4 sampled = texture(uTex, vUv);
                    color = sampled.rgb * sampled.a;
                }
                if (uTextured == 2) {
                    // Every sampler is read outside the branch so mip selection stays defined.
                    vec4 p0 = texture(uPart0, vUv);
                    vec4 p1 = texture(uPart1, vUv);
                    vec4 p2 = texture(uPart2, vUv);
                    vec4 p3 = texture(uPart3, vUv);
                    vec4 p4 = texture(uPart4, vUv);
                    vec4 p5 = texture(uPart5, vUv);
                    vec4 p6 = texture(uPart6, vUv);
                    vec4 p7 = texture(uPart7, vUv);
                    vec4 p8 = texture(uPart8, vUv);
                    vec4 p9 = texture(uPart9, vUv);
                    if (vPart.x > -0.5) {
                        int slot = int(vPart.x + 0.5);
                        vec4 sampled = slot == 0 ? p0 : slot == 1 ? p1 : slot == 2 ? p2 : slot == 3 ? p3 : slot == 4 ? p4 : slot == 5 ? p5 : slot == 6 ? p6 : slot == 7 ? p7 : slot == 8 ? p8 : p9;
                        if (vPart.y > 0.5 && sampled.a < 0.5)
                            discard;
                        color = sampled.rgb;
                    }
                }
                float alpha = 1.0;
                float metal = 0.0;
                float glow = 0.0;
                if (uPaint == 1) {
                    // Each body side has its own cells, so paint on one half does not show on the mirrored half.
                    int cell = int(vCell + 0.5) + (vSide < 0.0 ? 8 : 0);
                    vec2 inside = clamp(fract(vUv), uPaintPad, 1.0 - uPaintPad);
                    vec2 at = (vec2(float(cell % 4), float(cell / 4)) + inside) / vec2(4.0, 4.0);
                    vec4 paint = textureLod(uPaintTex, at, 0.0);
                    vec4 finish = textureLod(uPaintMat, at, 0.0);
                    color = color * (1.0 - paint.a) + paint.rgb;
                    metal = finish.r;
                    glow = finish.g;
                }
                if (uLit == 1) {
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
                    vec3 shaded = color * light + rim * vec3(0.10, 0.13, 0.20);
                    if (metal > 0.0) {
                        vec3 h = normalize(key + v);
                        float spec = pow(max(dot(n, h), 0.0), 40.0);
                        float up = reflect(-v, n).z * 0.5 + 0.5;
                        vec3 env = mix(vec3(0.16, 0.17, 0.22), vec3(0.95, 0.97, 1.05), smoothstep(0.15, 0.9, up));
                        vec3 shine = color * (env * 0.95 + lit * 0.35) + spec * (color * 0.9 + vec3(0.35));
                        shaded = mix(shaded, shine, metal);
                    }
                    color = mix(shaded, color, glow) + color * glow * 0.7;
                }
                if (uFade > 0.0) {
                    alpha = clamp(1.0 - distance(vWorld.xy, uFadeCenter.xy) / uFade, 0.0, 1.0);
                    alpha *= alpha;
                }
                fragColor = vec4(color, alpha * (1.0 - uSeeThrough));
            }
            """;
        var error = Link(vertex, fragment);
        var lineError = LinkLines(header);
        var extraError = LinkExtras(header);
        var backError = LinkBackdrop(header);
        DeviceStatus = error is null
            ? lineError is null
                ? $"OpenGL ready ({version}). A key light follows the camera, with fill and rim light. The grid is separate from the model."
                : $"OpenGL ready ({version}). Skeleton lines use the thin path. {lineError}"
            : error;
        if (backError is not null)
            DeviceStatus += " " + backError;
        if (extraError is not null)
            DeviceStatus += " " + extraError;
        RequestNextFrameRendering();
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        if (_gl is null)
            return;
        DeleteMesh();
        DeleteSkeleton(_gl);
        DeleteTexture();
        DeleteParts();
        DeletePaintResources(_gl);
        foreach (var slot in _slotGpu.Values)
            DeleteSlot(slot);
        _slotGpu.Clear();
        DeleteGrid();
        foreach (var shape in new[] { _arrow, _ring })
        {
            if (shape is null)
                continue;
            _gl.DeleteVertexArray(shape.Vao);
            _gl.DeleteBuffer(shape.Vertices);
            _gl.DeleteBuffer(shape.Triangles);
            _gl.DeleteBuffer(shape.Edges);
        }
        _arrow = _ring = null;
        if (_lineProgram != 0)
            _gl.DeleteProgram(_lineProgram);
        if (_backProgram != 0)
            _gl.DeleteProgram(_backProgram);
        if (_backVao != 0)
            _gl.DeleteVertexArray(_backVao);
        _backProgram = 0;
        _backVao = 0;
        if (_program != 0)
            _gl.DeleteProgram(_program);
        _lineProgram = 0;
        _program = 0;
        _gl.Dispose();
        _gl = null;
    }

    protected override unsafe void OnOpenGlRender(GlInterface glInterface, int fb)
    {
        if (_gl is null || _program == 0)
            return;
        var gl = _gl;
        var scale = (VisualRoot as Avalonia.Rendering.IRenderRoot)?.RenderScaling ?? 1;
        var width = Math.Max(1, (int)(Bounds.Width * scale));
        var height = Math.Max(1, (int)(Bounds.Height * scale));
        gl.BindFramebuffer(GLEnum.Framebuffer, (uint)fb);
        gl.Viewport(0, 0, (uint)width, (uint)height);
        gl.Enable(GLEnum.DepthTest);
        if (!_es)
            gl.Enable(GLEnum.ProgramPointSize);
        gl.DepthFunc(GLEnum.Less);
        gl.DepthMask(true);
        gl.ClearColor(0.047f, 0.063f, 0.11f, 1f);
        gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

        if (_pending)
            UploadPending(gl);
        if (_texturePending)
            UploadTexture(gl);
        if (_partsPending)
            UploadParts(gl);
        UploadSlots(gl);
        UploadPaint(gl);
        UploadExtras(gl);

        if (_backProgram != 0)
        {
            gl.Disable(GLEnum.DepthTest);
            gl.UseProgram(_backProgram);
            gl.BindVertexArray(_backVao);
            gl.DrawArrays(GLEnum.Triangles, 0, 3);
            gl.Enable(GLEnum.DepthTest);
        }

        var aspect = width / (float)height;
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4f, aspect, 0.05f, 500f);
        var eye = Eye();
        var view = Matrix4x4.CreateLookAt(eye, _target, Vector3.UnitZ);
        var viewProjection = view * projection;
        var forward = Vector3.Normalize(_target - eye);
        var right = Vector3.Cross(forward, Vector3.UnitZ);
        right = right.LengthSquared() < 0.000001f ? Vector3.UnitX : Vector3.Normalize(right);
        var up = Vector3.Normalize(Vector3.Cross(right, forward));
        var key = Vector3.Normalize(-forward * 0.75f + right * 0.45f + up * 0.35f + Vector3.UnitZ * 0.45f);
        gl.UseProgram(_program);
        UniformMat(_mvpLoc, viewProjection);
        UniformMat(_modelLoc, Matrix4x4.Identity);
        UniformMat(_worldLoc, Matrix4x4.Identity);
        gl.Uniform3(_lightLoc, key.X, key.Y, key.Z);
        gl.Uniform3(_eyeLoc, eye.X, eye.Y, eye.Z);
        gl.Uniform1(_useTexLoc, 0);
        gl.Uniform1(_texLoc, 0);
        gl.Uniform1(_fadeLoc, 0f);
        BindPaint(gl, false);

        if (_gridVertexCount > 0)
        {
            gl.Enable(GLEnum.Blend);
            gl.BlendFunc(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha);
            gl.DepthMask(false);
            gl.Uniform1(_litLoc, 0);
            gl.Uniform1(_fadeLoc, _gridExtent);
            gl.Uniform3(_fadeCenterLoc, 0f, 0f, 0f);
            gl.BindVertexArray(_gridVao);
            gl.Uniform3(_colorLoc, 0.21f, 0.26f, 0.38f);
            gl.DrawArrays(GLEnum.Lines, 0, (uint)_gridMinor);
            gl.Uniform3(_colorLoc, 0.36f, 0.43f, 0.60f);
            gl.DrawArrays(GLEnum.Lines, _gridMinor, (uint)_gridMajor);
            gl.Uniform3(_colorLoc, 0.94f, 0.38f, 0.38f);
            gl.DrawArrays(GLEnum.Lines, _gridMinor + _gridMajor, 2);
            gl.Uniform3(_colorLoc, 0.40f, 0.82f, 0.48f);
            gl.DrawArrays(GLEnum.Lines, _gridMinor + _gridMajor + 2, 2);
            gl.Uniform1(_fadeLoc, 0f);
            gl.DepthMask(true);
            gl.Disable(GLEnum.Blend);
        }

        if (_drawMesh && _meshIndexCount > 0)
        {
            if (!_showTriangles && !_wireframe)
                DrawPoints(gl, _modelMatrix * viewProjection, _modelMatrix);
            else
                DrawGeometry(gl, _meshVao, _meshEbo, _meshIndexCount, _edgeEbo, _edgeIndexCount, _modelMatrix * viewProjection, _modelMatrix, 0.56f, 0.64f, 0.78f, _hasTexture || _partCount > 0);
        }
        foreach (var slot in _slotGpu.Values)
        {
            if (slot.IndexCount == 0)
                continue;
            if (slot.Texture != 0)
                DrawTexturedSlot(gl, slot, viewProjection);
            else
                DrawGeometry(gl, slot.Vao, slot.Triangles, slot.IndexCount, slot.Edges, slot.EdgeCount, slot.World * viewProjection, slot.World, 0.86f, 0.62f, 0.36f, false);
        }
        DrawExtras(gl, viewProjection, eye, key);
        DrawGizmo(gl, viewProjection);
        // Last, so drawn armor, placed pieces, and 3D lines never cover the bones.
        if (_skeletonVertexCount > 0 || _jointCount > 0)
            DrawSkeleton(gl, _modelMatrix * viewProjection, width, height);
        DrawBrushRing(gl, viewProjection, width, height);
    }

    /// <summary>A placed piece or asset with its own texture. A glowing one (a spell effect) adds its light and writes no depth.</summary>
    private unsafe void DrawTexturedSlot(GL gl, SlotGpu slot, Matrix4x4 viewProjection)
    {
        UniformMat(_mvpLoc, slot.World * viewProjection);
        UniformMat(_modelLoc, MeshEdit.NormalMatrix(slot.World));
        UniformMat(_worldLoc, slot.World);
        gl.Uniform1(_useTexLoc, slot.Glow ? 3 : 1);
        gl.Uniform1(_litLoc, slot.Glow ? 0 : 1);
        gl.Uniform1(_paintLoc, 0);
        gl.Uniform3(_colorLoc, 1f, 1f, 1f);
        gl.ActiveTexture(GLEnum.Texture0);
        gl.BindTexture(GLEnum.Texture2D, slot.Texture);
        gl.Disable(GLEnum.CullFace);
        if (slot.Glow)
        {
            gl.Enable(GLEnum.Blend);
            gl.BlendFunc(GLEnum.One, GLEnum.One);
            gl.DepthMask(false);
        }
        gl.BindVertexArray(slot.Vao);
        gl.BindBuffer(GLEnum.ElementArrayBuffer, slot.Triangles);
        gl.DrawElements(GLEnum.Triangles, (uint)slot.IndexCount, GLEnum.UnsignedInt, (void*)0);
        if (slot.Glow)
        {
            gl.DepthMask(true);
            gl.BlendFunc(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha);
            gl.Disable(GLEnum.Blend);
        }
    }

    private unsafe void DrawGeometry(
        GL gl,
        uint vao,
        uint triangles,
        int triangleCount,
        uint edges,
        int edgeCount,
        Matrix4x4 mvp,
        Matrix4x4 model,
        float red,
        float green,
        float blue,
        bool textured)
    {
        UniformMat(_mvpLoc, mvp);
        UniformMat(_modelLoc, MeshEdit.NormalMatrix(model));
        UniformMat(_worldLoc, model);
        var perPart = textured && _partCount > 0;
        var sample = textured && _hasTexture && !perPart;
        gl.Uniform1(_useTexLoc, perPart ? 2 : sample ? 1 : 0);
        gl.Uniform1(_litLoc, 1);
        BindPaint(gl, vao == _meshVao);
        gl.Uniform3(_colorLoc, red, green, blue);
        if (sample)
        {
            gl.ActiveTexture(GLEnum.Texture0);
            gl.BindTexture(GLEnum.Texture2D, _texture);
        }
        if (perPart)
        {
            for (var i = 0; i < _partGl.Length; i++)
            {
                gl.ActiveTexture(GLEnum.Texture1 + i);
                gl.BindTexture(GLEnum.Texture2D, _partGl[i < _partCount ? i : 0]);
                gl.Uniform1(_partLoc[i], i + 1);
            }
            gl.ActiveTexture(GLEnum.Texture0);
        }
        if (_wireframe)
        {
            gl.Enable(GLEnum.PolygonOffsetFill);
            gl.PolygonOffset(1f, 1f);
        }
        gl.Disable(GLEnum.CullFace);
        gl.BindVertexArray(vao);
        gl.BindBuffer(GLEnum.ElementArrayBuffer, triangles);
        gl.DrawElements(GLEnum.Triangles, (uint)triangleCount, GLEnum.UnsignedInt, (void*)0);
        if (!_wireframe)
            return;
        gl.Disable(GLEnum.PolygonOffsetFill);
        gl.PolygonOffset(0f, 0f);
        gl.DepthFunc(GLEnum.Lequal);
        gl.Uniform1(_useTexLoc, 0);
        gl.Uniform1(_litLoc, 0);
        gl.Uniform1(_paintLoc, 0);
        gl.Uniform3(_colorLoc, 0.89f, 0.69f, 0.36f);
        gl.BindBuffer(GLEnum.ElementArrayBuffer, edges);
        gl.DrawElements(GLEnum.Lines, (uint)edgeCount, GLEnum.UnsignedInt, (void*)0);
        gl.DepthFunc(GLEnum.Less);
    }

    private void DrawSkeleton(GL gl, Matrix4x4 mvp, int width, int height)
    {
        gl.Disable(GLEnum.DepthTest);
        if (_lineProgram != 0)
        {
            gl.UseProgram(_lineProgram);
            UniformMat(_lineMvp, mvp);
            gl.Uniform2(_lineView, (float)width, (float)height);
            gl.Uniform1(_linePoint, 0);
            gl.BindVertexArray(_skeletonVao);
            gl.Uniform1(_lineWidthLoc, 5f);
            gl.Uniform3(_lineColor, 0.05f, 0.05f, 0.07f);
            gl.DrawArrays(GLEnum.Triangles, 0, (uint)_skeletonVertexCount);
            gl.Uniform1(_lineWidthLoc, 2.2f);
            gl.Uniform3(_lineColor, 0.96f, 0.82f, 0.46f);
            gl.DrawArrays(GLEnum.Triangles, 0, (uint)_skeletonVertexCount);
            if (_jointCount > 0)
            {
                gl.Uniform1(_linePoint, 1);
                gl.BindVertexArray(_jointVao);
                gl.Uniform1(_lineWidthLoc, 9f);
                gl.Uniform3(_lineColor, 0.05f, 0.05f, 0.07f);
                gl.DrawArrays(GLEnum.Points, 0, (uint)_jointCount);
                gl.Uniform1(_lineWidthLoc, 6f);
                gl.Uniform3(_lineColor, 1f, 0.93f, 0.72f);
                gl.DrawArrays(GLEnum.Points, 0, (uint)_jointCount);
            }
        }
        else if (_jointCount > 0)
        {
            gl.UseProgram(_program);
            UniformMat(_mvpLoc, mvp);
            UniformMat(_modelLoc, Matrix4x4.Identity);
            gl.Uniform1(_useTexLoc, 0);
            gl.Uniform1(_litLoc, 0);
            gl.Uniform3(_colorLoc, 0.93f, 0.78f, 0.42f);
            gl.BindVertexArray(_jointVao);
            gl.DrawArrays(GLEnum.Lines, 0, (uint)_jointCount);
        }
        gl.Enable(GLEnum.DepthTest);
        gl.UseProgram(_program);
    }

    /// <param name="rightTurns">While a tool owns the left button, the right button turns the view and the middle one slides it (brushes take the right button first, for their size).</param>
    public void BeginDrag(PointerPressedEventArgs e, IInputElement capture, bool rightTurns = false)
    {
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsLeftButtonPressed || (rightTurns && point.Properties.IsRightButtonPressed))
            _drag = Drag.Orbit;
        else if (point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed)
            _drag = Drag.Pan;
        else
            return;
        _last = e.GetPosition(this);
        e.Pointer.Capture(capture);
        e.Handled = true;
    }

    public void EndDrag(PointerReleasedEventArgs e)
    {
        _drag = Drag.None;
        e.Pointer.Capture(null);
    }

    public void DragMove(PointerEventArgs e)
    {
        if (_drag == Drag.None)
            return;
        var now = e.GetPosition(this);
        var dx = (float)(now.X - _last.X);
        var dy = (float)(now.Y - _last.Y);
        _last = now;
        if (_drag == Drag.Orbit)
        {
            _yaw -= dx * 0.01f;
            _pitch = Math.Clamp(_pitch + dy * 0.01f, -1.2f, 1.2f);
        }
        else
        {
            var eye = Eye();
            var forward = Vector3.Normalize(_target - eye);
            var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
            var up = Vector3.Normalize(Vector3.Cross(right, forward));
            var scale = _distance * 0.0022f;
            _target += (-dx * right + dy * up) * scale;
        }
        RequestNextFrameRendering();
        e.Handled = true;
    }

    public static readonly (float Yaw, float Pitch) FrontView = (0.7f, 0.35f);
    public static readonly (float Yaw, float Pitch) SideView = (0.7f + MathF.PI / 2f, 0.35f);
    public static readonly (float Yaw, float Pitch) BackView = (0.7f + MathF.PI, 0.35f);
    public static readonly (float Yaw, float Pitch) AboveView = (0.7f, 1.2f);

    public void LookAt(Vector3 target, float? distance = null)
    {
        _target = target;
        if (distance is { } d && float.IsFinite(d))
            _distance = Math.Clamp(d, 0.2f, 400f);
        RequestNextFrameRendering();
    }

    public void Look(float yaw, float pitch)
    {
        _yaw = yaw;
        _pitch = Math.Clamp(pitch, -1.2f, 1.2f);
        RequestNextFrameRendering();
    }

    /// <summary>
    /// Flies the camera for <paramref name="seconds"/>: <paramref name="move"/>.X is right, .Y forward, .Z up. Forward and
    /// sideways stay level with the ground, so W never dives into the floor; speed follows the zoom so it feels the same up close.
    /// </summary>
    public void Fly(Vector3 move, float seconds)
    {
        var forward = _target - Eye();
        forward.Z = 0;
        forward = forward.LengthSquared() < 1e-8f ? Vector3.UnitX : Vector3.Normalize(forward);
        var right = Vector3.Cross(forward, Vector3.UnitZ);
        _target += (right * move.X + forward * move.Y + Vector3.UnitZ * move.Z) * (_distance * 0.9f * seconds);
        RequestNextFrameRendering();
    }

    public void Zoom(PointerWheelEventArgs e)
    {
        _distance = Math.Clamp(_distance * MathF.Exp((float)(-e.Delta.Y) * 0.12f), 0.2f, 400f);
        RequestNextFrameRendering();
        e.Handled = true;
    }

    private void SyncSlots(IReadOnlyList<SlotDraw> slots)
    {
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var slot in slots)
        {
            live.Add(slot.Id);
            if (!_slotGpu.TryGetValue(slot.Id, out var gpu))
            {
                gpu = new SlotGpu();
                _slotGpu[slot.Id] = gpu;
            }
            gpu.World = slot.World;
            gpu.Glow = slot.Glow;
            if (!ReferenceEquals(gpu.Mesh, slot.Mesh) || !ReferenceEquals(gpu.Image, slot.Texture))
            {
                gpu.Mesh = slot.Mesh;
                gpu.Image = slot.Texture;
                gpu.Pending = true;
            }
        }
        foreach (var pair in _slotGpu)
        {
            if (live.Contains(pair.Key) || pair.Value.Mesh is null)
                continue;
            pair.Value.Mesh = null;
            pair.Value.Pending = true;
        }
    }

    private void UploadSlots(GL gl)
    {
        foreach (var slot in _slotGpu.Values)
        {
            if (!slot.Pending)
                continue;
            slot.Pending = false;
            DeleteSlot(slot);
            var mesh = slot.Mesh;
            if (mesh is null)
                continue;
            var image = slot.Image is { Width: > 0, Height: > 0 } picture && picture.Rgba.Length == picture.PixelCount * 4 && mesh.Uvs.Length >= mesh.VertexCount * 2 ? picture : null;
            var uploaded = UploadGeometry(gl, mesh.Positions, mesh.Normals, mesh.Indices, image is null ? null : mesh.Uvs);
            if (image is not null)
                slot.Texture = UploadImage(gl, image);
            slot.Vao = uploaded.Vao;
            slot.Vertices = uploaded.Vertices;
            slot.Triangles = uploaded.Triangles;
            slot.Edges = uploaded.Edges;
            slot.IndexCount = uploaded.IndexCount;
            slot.EdgeCount = uploaded.EdgeCount;
        }
    }

    private void DeleteSlot(SlotGpu slot)
    {
        if (_gl is null)
            return;
        if (slot.Vertices != 0)
            _gl.DeleteBuffer(slot.Vertices);
        if (slot.Triangles != 0)
            _gl.DeleteBuffer(slot.Triangles);
        if (slot.Edges != 0)
            _gl.DeleteBuffer(slot.Edges);
        if (slot.Vao != 0)
            _gl.DeleteVertexArray(slot.Vao);
        if (slot.Texture != 0)
            _gl.DeleteTexture(slot.Texture);
        slot.Vertices = slot.Triangles = slot.Edges = slot.Vao = slot.Texture = 0;
        slot.IndexCount = 0;
        slot.EdgeCount = 0;
    }

    private static unsafe uint UploadImage(GL gl, DecodedTexture image)
    {
        var id = gl.GenTexture();
        gl.ActiveTexture(GLEnum.Texture0);
        gl.BindTexture(GLEnum.Texture2D, id);
        gl.PixelStore(GLEnum.UnpackAlignment, 1);
        fixed (byte* pixels = image.Rgba)
        {
            gl.TexImage2D(GLEnum.Texture2D, 0, (int)GLEnum.Rgba, (uint)image.Width, (uint)image.Height, 0, GLEnum.Rgba, GLEnum.UnsignedByte, pixels);
        }
        gl.GenerateMipmap(GLEnum.Texture2D);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.LinearMipmapLinear);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Linear);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.Repeat);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.Repeat);
        return id;
    }

    /// <param name="uvs">Two floats per vertex, or null for an untextured shape.</param>
    private Geometry UploadGeometry(GL gl, float[] positions, float[] normals, uint[] indices, float[]? uvs = null)
    {
        const int width = 8;
        var interleaved = new float[positions.Length / 3 * width];
        for (var i = 0; i < positions.Length; i += 3)
        {
            var vertex = i / 3;
            var o = vertex * width;
            interleaved[o] = positions[i];
            interleaved[o + 1] = positions[i + 1];
            interleaved[o + 2] = positions[i + 2];
            interleaved[o + 3] = normals[i];
            interleaved[o + 4] = normals[i + 1];
            interleaved[o + 5] = normals[i + 2];
            if (uvs is not null)
            {
                interleaved[o + 6] = uvs[vertex * 2];
                interleaved[o + 7] = uvs[vertex * 2 + 1];
            }
        }
        var edges = Edges(indices);
        var geometry = new Geometry
        {
            Vao = gl.GenVertexArray(),
            Triangles = gl.GenBuffer(),
            Edges = gl.GenBuffer()
        };
        var vertices = gl.GenBuffer();
        gl.BindVertexArray(geometry.Vao);
        gl.BindBuffer(GLEnum.ArrayBuffer, vertices);
        gl.BufferData<float>(GLEnum.ArrayBuffer, interleaved, GLEnum.StaticDraw);
        gl.BindBuffer(GLEnum.ElementArrayBuffer, geometry.Triangles);
        gl.BufferData<uint>(GLEnum.ElementArrayBuffer, indices, GLEnum.StaticDraw);
        gl.BindBuffer(GLEnum.ElementArrayBuffer, geometry.Edges);
        gl.BufferData<uint>(GLEnum.ElementArrayBuffer, edges, GLEnum.StaticDraw);
        var stride = width * sizeof(float);
        gl.EnableVertexAttribArray(0);
        unsafe
        {
            gl.VertexAttribPointer(0, 3, GLEnum.Float, false, (uint)stride, (void*)0);
            gl.EnableVertexAttribArray(1);
            gl.VertexAttribPointer(1, 3, GLEnum.Float, false, (uint)stride, (void*)(3 * sizeof(float)));
            gl.EnableVertexAttribArray(2);
            gl.VertexAttribPointer(2, 2, GLEnum.Float, false, (uint)stride, (void*)(6 * sizeof(float)));
        }
        geometry.IndexCount = indices.Length;
        geometry.EdgeCount = edges.Length;
        geometry.Vertices = vertices;
        return geometry;
    }

    private void UploadPending(GL gl)
    {
        _pending = false;
        DeleteMesh();
        var positions = _pendingPositions;
        var normals = _pendingNormals;
        var indices = _pendingIndices;
        if (positions is null || normals is null || indices is null || positions.Length < 3 || indices.Length < 2)
        {
            _pointCount = 0;
            BuildGrid(gl, 8f, 1f, 0f);
            _gridFor = null;
            UploadSkeleton(gl);
            return;
        }

        var vertexCount = positions.Length / 3;
        var interleaved = new float[vertexCount * 12];
        var uvs = _pendingUvs;
        var slots = _pendingSlots;
        var cells = _pendingCells;
        var sides = _pendingSides;
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        for (var i = 0; i < positions.Length; i += 3)
        {
            var p = new Vector3(positions[i], positions[i + 1], positions[i + 2]);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
            var vertex = i / 3;
            var o = vertex * 12;
            interleaved[o] = p.X;
            interleaved[o + 1] = p.Y;
            interleaved[o + 2] = p.Z;
            interleaved[o + 3] = normals[i];
            interleaved[o + 4] = normals[i + 1];
            interleaved[o + 5] = normals[i + 2];
            if (uvs is not null && vertex * 2 + 1 < uvs.Length)
            {
                interleaved[o + 6] = uvs[vertex * 2];
                interleaved[o + 7] = uvs[vertex * 2 + 1];
            }
            if (slots is not null && vertex * 2 + 1 < slots.Length)
            {
                interleaved[o + 8] = slots[vertex * 2];
                interleaved[o + 9] = slots[vertex * 2 + 1];
            }
            else
                interleaved[o + 8] = -1f;
            if (cells is not null && vertex < cells.Length)
                interleaved[o + 10] = cells[vertex];
            interleaved[o + 11] = sides is not null && vertex < sides.Length ? sides[vertex] : 0f;
        }

        var edges = Edges(indices);
        _meshVao = gl.GenVertexArray();
        _meshVbo = gl.GenBuffer();
        _meshEbo = gl.GenBuffer();
        _edgeEbo = gl.GenBuffer();
        gl.BindVertexArray(_meshVao);
        gl.BindBuffer(GLEnum.ArrayBuffer, _meshVbo);
        gl.BufferData<float>(GLEnum.ArrayBuffer, interleaved, GLEnum.StaticDraw);
        gl.BindBuffer(GLEnum.ElementArrayBuffer, _meshEbo);
        gl.BufferData<uint>(GLEnum.ElementArrayBuffer, indices, GLEnum.StaticDraw);
        gl.BindBuffer(GLEnum.ElementArrayBuffer, _edgeEbo);
        gl.BufferData<uint>(GLEnum.ElementArrayBuffer, edges, GLEnum.StaticDraw);
        var stride = 12 * sizeof(float);
        gl.EnableVertexAttribArray(0);
        unsafe
        {
            gl.VertexAttribPointer(0, 3, GLEnum.Float, false, (uint)stride, (void*)0);
            gl.EnableVertexAttribArray(1);
            gl.VertexAttribPointer(1, 3, GLEnum.Float, false, (uint)stride, (void*)(3 * sizeof(float)));
            gl.EnableVertexAttribArray(2);
            gl.VertexAttribPointer(2, 2, GLEnum.Float, false, (uint)stride, (void*)(6 * sizeof(float)));
            gl.EnableVertexAttribArray(3);
            gl.VertexAttribPointer(3, 2, GLEnum.Float, false, (uint)stride, (void*)(8 * sizeof(float)));
            gl.EnableVertexAttribArray(4);
            gl.VertexAttribPointer(4, 1, GLEnum.Float, false, (uint)stride, (void*)(10 * sizeof(float)));
            gl.EnableVertexAttribArray(5);
            gl.VertexAttribPointer(5, 1, GLEnum.Float, false, (uint)stride, (void*)(11 * sizeof(float)));
        }
        _meshIndexCount = indices.Length;
        _edgeIndexCount = edges.Length;
        _pointCount = vertexCount;

        var center = (min + max) * 0.5f;
        var radius = MathF.Max(0.5f, (max - min).Length() * 0.5f);
        var gap = MathF.Max((max - min).Length() * 0.04f, 0.05f);
        // The floor is laid once per model; rebuilding it from each animated pose made the whole view bob while a run played.
        if (_frameOnUpload || !ReferenceEquals(_gridFor, _shown))
        {
            BuildGrid(gl, MathF.Max(4f, radius * 2.5f), NiceStep(radius), min.Z - gap);
            _gridFor = _shown;
        }
        if (_frameOnUpload)
        {
            _target = center;
            _distance = Math.Clamp(radius / MathF.Tan(MathF.PI / 8f) * 1.12f, 0.2f, 400f);
            _yaw = 0.7f;
            _pitch = 0.3f;
            _frameOnUpload = false;
        }
        UploadSkeleton(gl);
    }

    private void DeleteSkeleton(GL gl)
    {
        if (_skeletonVbo != 0)
            gl.DeleteBuffer(_skeletonVbo);
        if (_skeletonVao != 0)
            gl.DeleteVertexArray(_skeletonVao);
        if (_jointVbo != 0)
            gl.DeleteBuffer(_jointVbo);
        if (_jointVao != 0)
            gl.DeleteVertexArray(_jointVao);
        _skeletonVao = _skeletonVbo = _jointVao = _jointVbo = 0;
        _skeletonVertexCount = 0;
        _jointCount = 0;
    }

    // Each bone line becomes a screen-space quad, so it has a real width on OpenGL ES, which has no geometry shader.
    private void UploadSkeleton(GL gl)
    {
        DeleteSkeleton(gl);
        var lines = _skeletonPending;
        if (lines is null || lines.Length < 12)
            return;

        _jointVao = gl.GenVertexArray();
        _jointVbo = gl.GenBuffer();
        gl.BindVertexArray(_jointVao);
        gl.BindBuffer(GLEnum.ArrayBuffer, _jointVbo);
        gl.BufferData<float>(GLEnum.ArrayBuffer, lines, GLEnum.StaticDraw);
        gl.EnableVertexAttribArray(0);
        unsafe
        {
            gl.VertexAttribPointer(0, 3, GLEnum.Float, false, 6 * sizeof(float), (void*)0);
        }
        _jointCount = lines.Length / 6;

        var segments = lines.Length / 12;
        var quads = new float[segments * 6 * 7];
        var n = 0;
        void Put(int from, int to, float side)
        {
            quads[n++] = lines[from];
            quads[n++] = lines[from + 1];
            quads[n++] = lines[from + 2];
            quads[n++] = lines[to];
            quads[n++] = lines[to + 1];
            quads[n++] = lines[to + 2];
            quads[n++] = side;
        }
        for (var i = 0; i < segments; i++)
        {
            var a = i * 12;
            var b = a + 6;
            Put(a, b, 1f);
            Put(a, b, -1f);
            Put(b, a, -1f);
            Put(b, a, -1f);
            Put(a, b, -1f);
            Put(b, a, 1f);
        }
        _skeletonVao = gl.GenVertexArray();
        _skeletonVbo = gl.GenBuffer();
        gl.BindVertexArray(_skeletonVao);
        gl.BindBuffer(GLEnum.ArrayBuffer, _skeletonVbo);
        gl.BufferData<float>(GLEnum.ArrayBuffer, quads, GLEnum.StaticDraw);
        unsafe
        {
            var stride = (uint)(7 * sizeof(float));
            gl.EnableVertexAttribArray(0);
            gl.VertexAttribPointer(0, 3, GLEnum.Float, false, stride, (void*)0);
            gl.EnableVertexAttribArray(1);
            gl.VertexAttribPointer(1, 3, GLEnum.Float, false, stride, (void*)(3 * sizeof(float)));
            gl.EnableVertexAttribArray(2);
            gl.VertexAttribPointer(2, 1, GLEnum.Float, false, stride, (void*)(6 * sizeof(float)));
        }
        _skeletonVertexCount = segments * 6;
    }

    private unsafe void DrawPoints(GL gl, Matrix4x4 mvp, Matrix4x4 model)
    {
        if (_pointCount <= 0)
            return;
        UniformMat(_mvpLoc, mvp);
        UniformMat(_modelLoc, MeshEdit.NormalMatrix(model));
        UniformMat(_worldLoc, model);
        gl.Uniform1(_useTexLoc, 0);
        gl.Uniform1(_litLoc, 0);
        gl.Uniform3(_colorLoc, 0.93f, 0.86f, 0.62f);
        gl.BindVertexArray(_meshVao);
        gl.DrawArrays(GLEnum.Points, 0, (uint)_pointCount);
    }

    /// <summary>Where a model-space point lands on screen, in this control's pixels. False when it is behind the camera.</summary>
    public bool TryProject(Vector3 modelPoint, out Point screen)
    {
        screen = default;
        if (Bounds.Width < 2 || Bounds.Height < 2)
            return false;
        var aspect = (float)(Bounds.Width / Math.Max(Bounds.Height, 1));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4f, aspect, 0.05f, 500f);
        var view = Matrix4x4.CreateLookAt(Eye(), _target, Vector3.UnitZ);
        var clip = Vector4.Transform(new Vector4(Vector3.Transform(modelPoint, _modelMatrix), 1f), view * projection);
        if (clip.W <= 1e-5f)
            return false;
        screen = new Point((clip.X / clip.W + 1) * 0.5 * Bounds.Width, (1 - clip.Y / clip.W) * 0.5 * Bounds.Height);
        return true;
    }

    /// <summary>The pointer's ray in model space: where it starts and which way it points.</summary>
    public bool TryRay(Point point, out Vector3 origin, out Vector3 direction)
    {
        origin = direction = Vector3.Zero;
        if (Bounds.Width < 2 || Bounds.Height < 2)
            return false;
        var ndcX = (float)(point.X / Bounds.Width) * 2f - 1f;
        var ndcY = 1f - (float)(point.Y / Bounds.Height) * 2f;
        var aspect = (float)(Bounds.Width / Math.Max(Bounds.Height, 1));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4f, aspect, 0.05f, 500f);
        var view = Matrix4x4.CreateLookAt(Eye(), _target, Vector3.UnitZ);
        if (!Matrix4x4.Invert(view * projection, out var inverse) || !Matrix4x4.Invert(_modelMatrix, out var modelInverse))
            return false;
        origin = Vector3.Transform(Unproject(inverse, ndcX, ndcY, -1f), modelInverse);
        direction = Vector3.Transform(Unproject(inverse, ndcX, ndcY, 1f), modelInverse) - origin;
        return direction.LengthSquared() > 1e-12f;
    }

    public bool TryHit(Point point, out Vector3 position, out Vector3 normal)
    {
        position = Vector3.Zero;
        normal = Vector3.UnitZ;
        var positions = _hitPositions;
        var indices = _hitIndices;
        if (positions is null || indices is null || Bounds.Width < 2 || Bounds.Height < 2)
            return false;
        var ndcX = (float)(point.X / Bounds.Width) * 2f - 1f;
        var ndcY = 1f - (float)(point.Y / Bounds.Height) * 2f;
        var aspect = (float)(Bounds.Width / Math.Max(Bounds.Height, 1));
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4f, aspect, 0.05f, 500f);
        var view = Matrix4x4.CreateLookAt(Eye(), _target, Vector3.UnitZ);
        if (!Matrix4x4.Invert(view * projection, out var inverse))
            return false;
        var near = Unproject(inverse, ndcX, ndcY, -1f);
        var far = Unproject(inverse, ndcX, ndcY, 1f);
        if (!Matrix4x4.Invert(_modelMatrix, out var modelInverse))
            return false;
        var origin = Vector3.Transform(near, modelInverse);
        var end = Vector3.Transform(far, modelInverse);
        var direction = end - origin;
        var best = float.PositiveInfinity;
        var hit = false;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = At(positions, indices[i]);
            var b = At(positions, indices[i + 1]);
            var c = At(positions, indices[i + 2]);
            if (!RayTriangle(origin, direction, a, b, c, out var distance, out var face))
                continue;
            if (distance >= best)
                continue;
            best = distance;
            position = origin + direction * distance;
            normal = face;
            hit = true;
        }
        return hit;
    }

    private static Vector3 Unproject(Matrix4x4 inverse, float x, float y, float z)
    {
        var world = Vector4.Transform(new Vector4(x, y, z, 1f), inverse);
        return new Vector3(world.X, world.Y, world.Z) / world.W;
    }

    private static Vector3 At(float[] positions, uint index)
    {
        var o = (int)index * 3;
        if (o < 0 || o + 2 >= positions.Length)
            return Vector3.Zero;
        return new Vector3(positions[o], positions[o + 1], positions[o + 2]);
    }

    private static bool RayTriangle(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c, out float distance, out Vector3 normal)
    {
        distance = 0;
        normal = Vector3.UnitZ;
        var edge1 = b - a;
        var edge2 = c - a;
        var p = Vector3.Cross(direction, edge2);
        var det = Vector3.Dot(edge1, p);
        if (MathF.Abs(det) < 0.0000001f)
            return false;
        var inv = 1f / det;
        var t = origin - a;
        var u = Vector3.Dot(t, p) * inv;
        if (u < 0 || u > 1)
            return false;
        var q = Vector3.Cross(t, edge1);
        var v = Vector3.Dot(direction, q) * inv;
        if (v < 0 || u + v > 1)
            return false;
        distance = Vector3.Dot(edge2, q) * inv;
        if (distance < 0 || distance > 1)
            return false;
        var face = Vector3.Cross(edge1, edge2);
        if (face.LengthSquared() < 0.0000001f)
            return false;
        normal = Vector3.Normalize(face);
        return true;
    }

    private static uint[] Edges(uint[] triangles)
    {
        if (triangles.Length % 3 != 0)
            return triangles;
        var lines = new uint[triangles.Length * 2];
        var n = 0;
        for (var i = 0; i < triangles.Length; i += 3)
        {
            lines[n++] = triangles[i];
            lines[n++] = triangles[i + 1];
            lines[n++] = triangles[i + 1];
            lines[n++] = triangles[i + 2];
            lines[n++] = triangles[i + 2];
            lines[n++] = triangles[i];
        }
        return lines;
    }

    private void BuildGrid(GL gl, float extent, float step, float planeZ)
    {
        DeleteGrid();
        var minor = new List<float>();
        var major = new List<float>();
        var axes = new List<float>();
        void Add(List<float> into, float x0, float y0, float x1, float y1)
        {
            into.Add(x0); into.Add(y0); into.Add(planeZ);
            into.Add(0); into.Add(0); into.Add(1);
            into.Add(x1); into.Add(y1); into.Add(planeZ);
            into.Add(0); into.Add(0); into.Add(1);
        }
        var count = Math.Clamp((int)MathF.Ceiling(extent / step), 4, 200);
        extent = count * step;
        for (var i = -count; i <= count; i++)
        {
            if (i == 0)
                continue;
            var t = i * step;
            var into = i % 5 == 0 ? major : minor;
            Add(into, -extent, t, extent, t);
            Add(into, t, -extent, t, extent);
        }
        Add(axes, -extent, 0, extent, 0);
        Add(axes, 0, -extent, 0, extent);
        _gridMinor = minor.Count / 6;
        _gridMajor = major.Count / 6;
        _gridExtent = extent;
        var lines = new List<float>(minor.Count + major.Count + axes.Count);
        lines.AddRange(minor);
        lines.AddRange(major);
        lines.AddRange(axes);
        _gridVao = gl.GenVertexArray();
        _gridVbo = gl.GenBuffer();
        gl.BindVertexArray(_gridVao);
        gl.BindBuffer(GLEnum.ArrayBuffer, _gridVbo);
        gl.BufferData<float>(GLEnum.ArrayBuffer, CollectionsMarshal(lines), GLEnum.StaticDraw);
        unsafe
        {
            gl.EnableVertexAttribArray(0);
            gl.VertexAttribPointer(0, 3, GLEnum.Float, false, 6 * sizeof(float), (void*)0);
            gl.EnableVertexAttribArray(1);
            gl.VertexAttribPointer(1, 3, GLEnum.Float, false, 6 * sizeof(float), (void*)(3 * sizeof(float)));
        }
        _gridVertexCount = lines.Count / 6;
    }

    private static float[] CollectionsMarshal(List<float> lines) => lines.ToArray();

    private static float NiceStep(float radius)
    {
        var raw = MathF.Max(radius / 4f, 0.25f);
        var power = MathF.Pow(10, MathF.Floor(MathF.Log10(raw)));
        var scaled = raw / power;
        var nice = scaled < 2 ? 1 : scaled < 5 ? 2 : 5;
        return nice * power;
    }

    private Vector3 Eye()
    {
        var cp = MathF.Cos(_pitch);
        return _target + new Vector3(
            _distance * cp * MathF.Cos(_yaw),
            _distance * cp * MathF.Sin(_yaw),
            _distance * MathF.Sin(_pitch));
    }

    private void DeleteMesh()
    {
        if (_gl is null)
            return;
        if (_meshVbo != 0)
            _gl.DeleteBuffer(_meshVbo);
        if (_meshEbo != 0)
            _gl.DeleteBuffer(_meshEbo);
        if (_edgeEbo != 0)
            _gl.DeleteBuffer(_edgeEbo);
        if (_meshVao != 0)
            _gl.DeleteVertexArray(_meshVao);
        _meshVbo = _meshEbo = _edgeEbo = _meshVao = 0;
        _meshIndexCount = 0;
        _pointCount = 0;
        _edgeIndexCount = 0;
    }

    private unsafe void UploadTexture(GL gl)
    {
        _texturePending = false;
        DeleteTexture();
        var image = _pendingTexture;
        if (image is null || image.Width <= 0 || image.Height <= 0 || image.Rgba.Length != image.PixelCount * 4)
        {
            _hasTexture = false;
            return;
        }
        _texture = gl.GenTexture();
        gl.ActiveTexture(GLEnum.Texture0);
        gl.BindTexture(GLEnum.Texture2D, _texture);
        gl.PixelStore(GLEnum.UnpackAlignment, 1);
        fixed (byte* pixels = image.Rgba)
        {
            gl.TexImage2D(GLEnum.Texture2D, 0, (int)GLEnum.Rgba, (uint)image.Width, (uint)image.Height, 0, GLEnum.Rgba, GLEnum.UnsignedByte, pixels);
        }
        gl.GenerateMipmap(GLEnum.Texture2D);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.LinearMipmapLinear);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Linear);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)GLEnum.ClampToEdge);
        gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)GLEnum.ClampToEdge);
        _hasTexture = true;
    }

    private unsafe void UploadParts(GL gl)
    {
        _partsPending = false;
        DeleteParts();
        var parts = _pendingParts;
        for (var i = 0; i < parts.Count && i < _partGl.Length; i++)
        {
            var image = parts[i].Image;
            if (image.Width <= 0 || image.Height <= 0 || image.Rgba.Length != image.PixelCount * 4)
                break;
            var id = gl.GenTexture();
            gl.ActiveTexture(GLEnum.Texture0);
            gl.BindTexture(GLEnum.Texture2D, id);
            gl.PixelStore(GLEnum.UnpackAlignment, 1);
            fixed (byte* pixels = image.Rgba)
            {
                gl.TexImage2D(GLEnum.Texture2D, 0, (int)GLEnum.Rgba, (uint)image.Width, (uint)image.Height, 0, GLEnum.Rgba, GLEnum.UnsignedByte, pixels);
            }
            gl.GenerateMipmap(GLEnum.Texture2D);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.LinearMipmapLinear);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Linear);
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapS, (int)(parts[i].WrapX ? GLEnum.Repeat : GLEnum.ClampToEdge));
            gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureWrapT, (int)(parts[i].WrapY ? GLEnum.Repeat : GLEnum.ClampToEdge));
            _partGl[i] = id;
            _partCount = i + 1;
        }
    }

    private void DeleteParts()
    {
        if (_gl is null)
            return;
        for (var i = 0; i < _partGl.Length; i++)
        {
            if (_partGl[i] != 0)
                _gl.DeleteTexture(_partGl[i]);
            _partGl[i] = 0;
        }
        _partCount = 0;
    }

    private void DeleteTexture()
    {
        if (_gl is null || _texture == 0)
            return;
        _gl.DeleteTexture(_texture);
        _texture = 0;
        _hasTexture = false;
    }

    private void DeleteGrid()
    {
        if (_gl is null)
            return;
        if (_gridVbo != 0)
            _gl.DeleteBuffer(_gridVbo);
        if (_gridVao != 0)
            _gl.DeleteVertexArray(_gridVao);
        _gridVbo = _gridVao = 0;
        _gridVertexCount = 0;
    }

    private string? Link(string vertex, string fragment)
    {
        var gl = _gl!;
        var vs = Compile(GLEnum.VertexShader, vertex);
        if (vs.Error is not null)
            return vs.Error;
        var fs = Compile(GLEnum.FragmentShader, fragment);
        if (fs.Error is not null)
            return fs.Error;
        _program = gl.CreateProgram();
        gl.AttachShader(_program, vs.Shader);
        gl.AttachShader(_program, fs.Shader);
        gl.LinkProgram(_program);
        gl.GetProgram(_program, GLEnum.LinkStatus, out int linked);
        gl.DeleteShader(vs.Shader);
        gl.DeleteShader(fs.Shader);
        if (linked == 0)
        {
            gl.GetProgramInfoLog(_program, out string log);
            return "The viewport shader did not link. " + log;
        }
        _mvpLoc = gl.GetUniformLocation(_program, "uMvp");
        _modelLoc = gl.GetUniformLocation(_program, "uModel");
        _colorLoc = gl.GetUniformLocation(_program, "uColor");
        _lightLoc = gl.GetUniformLocation(_program, "uLight");
        _litLoc = gl.GetUniformLocation(_program, "uLit");
        _useTexLoc = gl.GetUniformLocation(_program, "uTextured");
        _texLoc = gl.GetUniformLocation(_program, "uTex");
        _worldLoc = gl.GetUniformLocation(_program, "uWorld");
        for (var i = 0; i < _partLoc.Length; i++)
            _partLoc[i] = gl.GetUniformLocation(_program, "uPart" + i);
        _eyeLoc = gl.GetUniformLocation(_program, "uEye");
        _fadeLoc = gl.GetUniformLocation(_program, "uFade");
        _seeThroughLoc = gl.GetUniformLocation(_program, "uSeeThrough");
        _fadeCenterLoc = gl.GetUniformLocation(_program, "uFadeCenter");
        FindPaintUniforms(gl);
        return null;
    }

    private string? LinkLines(string header)
    {
        var gl = _gl!;
        var vertex = header + """
            layout(location = 0) in vec3 aPos;
            layout(location = 1) in vec3 aOther;
            layout(location = 2) in float aSide;
            uniform mat4 uMvp;
            uniform vec2 uViewport;
            uniform float uWidth;
            uniform int uPoint;
            void main() {
                vec4 a = uMvp * vec4(aPos, 1.0);
                gl_PointSize = uWidth;
                if (uPoint == 1) {
                    gl_Position = a;
                    return;
                }
                vec4 b = uMvp * vec4(aOther, 1.0);
                if (a.w <= 0.0 || b.w <= 0.0) {
                    gl_Position = vec4(0.0, 0.0, -2.0, 1.0);
                    return;
                }
                vec2 dir = (b.xy / b.w - a.xy / a.w) * uViewport;
                float len = length(dir);
                if (len < 0.0001) {
                    gl_Position = a;
                    return;
                }
                dir /= len;
                vec2 off = vec2(-dir.y, dir.x) * aSide * uWidth / uViewport;
                gl_Position = a + vec4(off * a.w, 0.0, 0.0);
            }
            """;
        var fragment = header + """
            uniform vec3 uColor;
            uniform int uPoint;
            out vec4 fragColor;
            void main() {
                if (uPoint == 1) {
                    vec2 d = gl_PointCoord - vec2(0.5);
                    if (dot(d, d) > 0.25)
                        discard;
                }
                fragColor = vec4(uColor, 1.0);
            }
            """;
        var vs = Compile(GLEnum.VertexShader, vertex);
        if (vs.Error is not null)
            return vs.Error;
        var fs = Compile(GLEnum.FragmentShader, fragment);
        if (fs.Error is not null)
            return fs.Error;
        _lineProgram = gl.CreateProgram();
        gl.AttachShader(_lineProgram, vs.Shader);
        gl.AttachShader(_lineProgram, fs.Shader);
        gl.LinkProgram(_lineProgram);
        gl.GetProgram(_lineProgram, GLEnum.LinkStatus, out int linked);
        gl.DeleteShader(vs.Shader);
        gl.DeleteShader(fs.Shader);
        if (linked == 0)
        {
            gl.GetProgramInfoLog(_lineProgram, out string log);
            gl.DeleteProgram(_lineProgram);
            _lineProgram = 0;
            return "The skeleton line shader did not link. " + log;
        }
        _lineMvp = gl.GetUniformLocation(_lineProgram, "uMvp");
        _lineView = gl.GetUniformLocation(_lineProgram, "uViewport");
        _lineWidthLoc = gl.GetUniformLocation(_lineProgram, "uWidth");
        _lineColor = gl.GetUniformLocation(_lineProgram, "uColor");
        _linePoint = gl.GetUniformLocation(_lineProgram, "uPoint");
        return null;
    }

    private string? LinkBackdrop(string header)
    {
        var gl = _gl!;
        var vertex = header + """
            out vec2 vPos;
            void main() {
                vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2)) * 2.0 - 1.0;
                vPos = p;
                gl_Position = vec4(p, 0.0, 1.0);
            }
            """;
        var fragment = header + """
            in vec2 vPos;
            out vec4 fragColor;
            void main() {
                vec3 low = vec3(0.030, 0.040, 0.075);
                vec3 high = vec3(0.115, 0.150, 0.245);
                vec3 color = mix(low, high, smoothstep(-1.0, 1.0, vPos.y));
                float edge = length(vPos * vec2(0.85, 1.0));
                color *= 1.0 - 0.38 * smoothstep(0.55, 1.5, edge);
                fragColor = vec4(color, 1.0);
            }
            """;
        var vs = Compile(GLEnum.VertexShader, vertex);
        if (vs.Error is not null)
            return vs.Error;
        var fs = Compile(GLEnum.FragmentShader, fragment);
        if (fs.Error is not null)
            return fs.Error;
        _backProgram = gl.CreateProgram();
        gl.AttachShader(_backProgram, vs.Shader);
        gl.AttachShader(_backProgram, fs.Shader);
        gl.LinkProgram(_backProgram);
        gl.GetProgram(_backProgram, GLEnum.LinkStatus, out int linked);
        gl.DeleteShader(vs.Shader);
        gl.DeleteShader(fs.Shader);
        if (linked == 0)
        {
            gl.GetProgramInfoLog(_backProgram, out string log);
            gl.DeleteProgram(_backProgram);
            _backProgram = 0;
            return "The backdrop shader did not link. " + log;
        }
        _backVao = gl.GenVertexArray();
        return null;
    }

    private (uint Shader, string? Error) Compile(GLEnum type, string source)
    {
        var gl = _gl!;
        var shader = gl.CreateShader(type);
        gl.ShaderSource(shader, source);
        gl.CompileShader(shader);
        gl.GetShader(shader, GLEnum.CompileStatus, out int ok);
        if (ok != 0)
            return (shader, null);
        gl.GetShaderInfoLog(shader, out string log);
        return (shader, "The viewport shader did not compile. " + log);
    }

    private unsafe void UniformMat(int location, Matrix4x4 matrix)
    {
        var values = stackalloc float[16]
        {
            matrix.M11, matrix.M21, matrix.M31, matrix.M41,
            matrix.M12, matrix.M22, matrix.M32, matrix.M42,
            matrix.M13, matrix.M23, matrix.M33, matrix.M43,
            matrix.M14, matrix.M24, matrix.M34, matrix.M44
        };
        // System.Numerics multiplies row vectors (v * M). GLSL multiplies column vectors (M * v).
        _gl!.UniformMatrix4(location, 1, true, values);
    }

    private enum Drag
    {
        None,
        Orbit,
        Pan
    }

    private sealed class SlotGpu
    {
        public ModelMesh? Mesh;
        public Matrix4x4 World = Matrix4x4.Identity;
        public bool Pending;
        public uint Vao;
        public uint Vertices;
        public uint Triangles;
        public uint Edges;
        public int IndexCount;
        public int EdgeCount;
        public DecodedTexture? Image;
        public uint Texture;
        public bool Glow;
    }

    // ---------- move arrows for a selected asset ----------

    private Geometry? _arrow;
    private Geometry? _ring;
    private const float RingRadius = 0.72f; // share of the arrow length
    private Vector3? _gizmoCenter;
    private float _gizmoLength = 1f;
    private int _gizmoHot = -1;

    /// <summary>Shows red, green, and blue arrows along X, Y, and Z at a model-space point; null hides them. <paramref name="hot"/> is drawn yellow.</summary>
    public void SetGizmo(Vector3? center, float length, int hot)
    {
        if (_gizmoCenter == center && _gizmoLength == length && _gizmoHot == hot)
            return;
        _gizmoCenter = center;
        _gizmoLength = length;
        _gizmoHot = hot;
        RequestNextFrameRendering();
    }

    private static Vector3 GizmoAxis(int axis) => axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ;

    /// <summary>A point on the ring that turns about <paramref name="axis"/> (0 X, 1 Y, 2 Z), at an angle; increasing angles turn right-handed.</summary>
    private Vector3 RingPoint(Vector3 center, int axis, float angle)
    {
        var u = GizmoAxis((axis + 1) % 3);
        var v = GizmoAxis((axis + 2) % 3);
        return center + (u * MathF.Cos(angle) + v * MathF.Sin(angle)) * (_gizmoLength * RingRadius);
    }

    /// <summary>The ring sample nearest the pointer on screen: its angle and pixel distance.</summary>
    private (float Angle, double Distance) NearestOnRing(Vector3 center, int axis, Point pointer)
    {
        const int samples = 64;
        var best = (Angle: 0f, Distance: double.MaxValue);
        Point? last = null;
        var lastAngle = 0f;
        for (var i = 0; i <= samples; i++)
        {
            var angle = i * MathF.Tau / samples;
            if (!TryProject(RingPoint(center, axis, angle), out var b))
            {
                last = null;
                continue;
            }
            if (last is { } a)
            {
                var dx = b.X - a.X;
                var dy = b.Y - a.Y;
                var lengthSquared = dx * dx + dy * dy;
                var t = lengthSquared < 1e-6 ? 0 : Math.Clamp(((pointer.X - a.X) * dx + (pointer.Y - a.Y) * dy) / lengthSquared, 0, 1);
                var px = a.X + dx * t - pointer.X;
                var py = a.Y + dy * t - pointer.Y;
                var distance = Math.Sqrt(px * px + py * py);
                if (distance < best.Distance)
                    best = (lastAngle + (float)t * (angle - lastAngle), distance);
            }
            last = b;
            lastAngle = angle;
        }
        return best;
    }

    /// <summary>
    /// The handle within 10 pixels of the pointer: 0, 1, 2 for the X, Y, Z arrows, 3, 4, 5 for the rings that turn
    /// about X, Y, Z, or -1.
    /// </summary>
    public int GizmoAxisAt(Point pointer)
    {
        if (_gizmoCenter is not { } center || !TryProject(center, out var a))
            return -1;
        var best = -1;
        var bestDistance = 10.0;
        for (var axis = 0; axis < 3; axis++)
        {
            var distance = NearestOnRing(center, axis, pointer).Distance;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = axis + 3;
            }
        }
        for (var axis = 0; axis < 3; axis++)
        {
            if (!TryProject(center + GizmoAxis(axis) * _gizmoLength, out var b))
                continue;
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var lengthSquared = dx * dx + dy * dy;
            var t = lengthSquared < 1e-6 ? 0 : Math.Clamp(((pointer.X - a.X) * dx + (pointer.Y - a.Y) * dy) / lengthSquared, 0.15, 1.0);
            var px = a.X + dx * t - pointer.X;
            var py = a.Y + dy * t - pointer.Y;
            var distance = Math.Sqrt(px * px + py * py);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = axis;
            }
        }
        return best;
    }

    /// <summary>How far along an arrow, in model units, the pointer moved from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public Vector3 GizmoStep(int axis, Point from, Point to)
    {
        if (_gizmoCenter is not { } center || axis < 0 || !TryProject(center, out var a) || !TryProject(center + GizmoAxis(axis) * _gizmoLength, out var b))
            return Vector3.Zero;
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared < 4)
            return Vector3.Zero;
        var along = ((to.X - from.X) * dx + (to.Y - from.Y) * dy) / lengthSquared;
        return GizmoAxis(axis) * (float)(along * _gizmoLength);
    }

    /// <summary>How many degrees a drag from <paramref name="from"/> to <paramref name="to"/> turns a ring handle (3, 4, 5 for X, Y, Z).</summary>
    public float GizmoTurn(int handle, Point from, Point to)
    {
        var axis = handle - 3;
        if (_gizmoCenter is not { } center || axis is < 0 or > 2)
            return 0f;
        var angle = NearestOnRing(center, axis, from).Angle;
        // The ring's direction on screen where it was grabbed: a drag along it turns the same way.
        const float step = 0.05f;
        if (!TryProject(RingPoint(center, axis, angle - step), out var a) || !TryProject(RingPoint(center, axis, angle + step), out var b))
            return 0f;
        var tx = (b.X - a.X) / (2 * step);
        var ty = (b.Y - a.Y) / (2 * step);
        var lengthSquared = tx * tx + ty * ty;
        if (lengthSquared < 1)
            return 0f;
        var radians = ((to.X - from.X) * tx + (to.Y - from.Y) * ty) / lengthSquared;
        return (float)(radians * 180 / Math.PI);
    }

    private unsafe void DrawGizmo(GL gl, Matrix4x4 viewProjection)
    {
        if (_gizmoCenter is not { } center)
            return;
        _arrow ??= BuildArrow(gl);
        _ring ??= BuildRing(gl);
        gl.Disable(GLEnum.DepthTest);
        gl.Enable(GLEnum.Blend);
        gl.BlendFunc(GLEnum.SrcAlpha, GLEnum.OneMinusSrcAlpha);
        gl.Uniform1(_useTexLoc, 0);
        gl.Uniform1(_litLoc, 0);
        BindPaint(gl, false);
        for (var handle = 0; handle < 6; handle++)
        {
            var axis = handle % 3;
            var shape = handle < 3 ? _arrow : _ring;
            var size = handle < 3 ? _gizmoLength : _gizmoLength * RingRadius;
            var turn = axis == 0 ? Matrix4x4.Identity : axis == 1 ? Matrix4x4.CreateRotationZ(MathF.PI / 2f) : Matrix4x4.CreateRotationY(-MathF.PI / 2f);
            var model = Matrix4x4.CreateScale(size) * turn * Matrix4x4.CreateTranslation(center) * _modelMatrix;
            gl.BindVertexArray(shape.Vao);
            gl.BindBuffer(GLEnum.ElementArrayBuffer, shape.Triangles);
            UniformMat(_mvpLoc, model * viewProjection);
            UniformMat(_modelLoc, MeshEdit.NormalMatrix(model));
            UniformMat(_worldLoc, model);
            // Arrows are red, green, blue; rings are pink, teal, violet so turning never looks like sliding. The handle under the pointer is solid yellow, the rest see-through.
            var color = handle == _gizmoHot ? new Vector3(1f, 0.86f, 0.3f)
                : handle switch
                {
                    0 => new Vector3(0.94f, 0.3f, 0.3f),
                    1 => new Vector3(0.36f, 0.86f, 0.42f),
                    2 => new Vector3(0.3f, 0.5f, 1f),
                    3 => new Vector3(1f, 0.45f, 0.75f),
                    4 => new Vector3(0.3f, 0.9f, 0.85f),
                    _ => new Vector3(0.68f, 0.5f, 1f),
                };
            gl.Uniform3(_colorLoc, color.X, color.Y, color.Z);
            gl.Uniform1(_seeThroughLoc, handle == _gizmoHot ? 0f : 0.6f);
            gl.DrawElements(GLEnum.Triangles, (uint)shape.IndexCount, GLEnum.UnsignedInt, (void*)0);
        }
        gl.Uniform1(_seeThroughLoc, 0f);
        gl.Disable(GLEnum.Blend);
        gl.Enable(GLEnum.DepthTest);
    }

    /// <summary>A thin unit ring in the YZ plane, the one that turns about X.</summary>
    private Geometry BuildRing(GL gl)
    {
        const int around = 64, sides = 6;
        const float tube = 0.025f;
        var positions = new List<float>();
        var indices = new List<uint>();
        for (var i = 0; i < around; i++)
        {
            var a = i * MathF.Tau / around;
            var radial = new Vector3(0, MathF.Cos(a), MathF.Sin(a));
            for (var j = 0; j < sides; j++)
            {
                var b = j * MathF.Tau / sides;
                var p = radial * (1f + tube * MathF.Cos(b)) + Vector3.UnitX * (tube * MathF.Sin(b));
                positions.AddRange([p.X, p.Y, p.Z]);
                var ni = (i + 1) % around;
                var nj = (j + 1) % sides;
                indices.AddRange([(uint)(i * sides + j), (uint)(ni * sides + j), (uint)(ni * sides + nj), (uint)(i * sides + j), (uint)(ni * sides + nj), (uint)(i * sides + nj)]);
            }
        }
        var normals = new float[positions.Count];
        for (var i = 0; i < normals.Length; i += 3)
            normals[i] = 1f;
        return UploadGeometry(gl, positions.ToArray(), normals, indices.ToArray());
    }

    /// <summary>A unit arrow along +X: a thin shaft and a cone tip.</summary>
    private Geometry BuildArrow(GL gl)
    {
        const int sides = 10;
        var positions = new List<float>();
        var indices = new List<uint>();
        void Ring(float x, float radius)
        {
            for (var i = 0; i < sides; i++)
            {
                var angle = i * MathF.Tau / sides;
                positions.AddRange([x, MathF.Cos(angle) * radius, MathF.Sin(angle) * radius]);
            }
        }
        void Band(int from, int to)
        {
            for (var i = 0; i < sides; i++)
            {
                var j = (i + 1) % sides;
                indices.AddRange([(uint)(from + i), (uint)(to + i), (uint)(to + j), (uint)(from + i), (uint)(to + j), (uint)(from + j)]);
            }
        }
        Ring(0.12f, 0.022f);
        Ring(0.76f, 0.022f);
        Ring(0.76f, 0.075f);
        Band(0, sides);
        Band(sides, sides * 2);
        var tip = (uint)(positions.Count / 3);
        positions.AddRange([1f, 0f, 0f]);
        for (var i = 0; i < sides; i++)
            indices.AddRange([(uint)(sides * 2 + i), tip, (uint)(sides * 2 + (i + 1) % sides)]);
        var normals = new float[positions.Count];
        for (var i = 0; i < normals.Length; i += 3)
            normals[i] = 1f;
        return UploadGeometry(gl, positions.ToArray(), normals, indices.ToArray());
    }

    private sealed class Geometry
    {
        public uint Vao;
        public uint Vertices;
        public uint Triangles;
        public uint Edges;
        public int IndexCount;
        public int EdgeCount;
    }
}
