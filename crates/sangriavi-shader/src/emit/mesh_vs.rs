//! The vertex shader that draws a mesh program run as compute on a host
//! without mesh shaders (`D3D12-MESH-COMPUTE-FALLBACK`). The compute
//! variant ([`super::set_host_mesh_shaders`]) writes each group's vertices,
//! primitive indices and per-primitive outputs to [`super::SLOT_MESH_OUT`]
//! in its [`MeshOut`] layout; the draw that follows is a triangle list of
//! `3 * max_primitives` vertices and one instance a group, with this shader
//! in front of the title's pixel shader, reading the same buffer as the root
//! SRV [`super::SLOT_MESH_IN`]. (An indirect dispatch draws with the
//! header's arguments, which the groups wrote.)
//!
//! Vertex `id` of instance `g` is corner `id % 3` of primitive `id / 3` of
//! group `g`. A group past [`MeshOut::groups_cap`] or a culled/degenerate
//! primitive (`i0 == i1`, `i1 == i2`, `i0 == i2`, including `(0, 0, 0)`)
//! skips all vertex/primitive attribute loads and outputs NaN in SV_Position
//! so the rasterizer discards it immediately without extra VRAM traffic.

use super::bitcode::{Attr, Bin, Term};
use super::container::SigElement;
use super::shader::{MeshOut, Shader};
use crate::ShaderError;
use crate::dxbc::{Container, FourCC};

/// The pass-through vertex shader (a DXIL container) for a mesh program
/// translated as compute with `layout`, drawn with the translated pixel
/// shader `ps` (its [`super::HostShader::dxil`]) if the pipeline has one.
pub fn mesh_vs(layout: &MeshOut, ps: Option<&[u8]>) -> Result<Vec<u8>, ShaderError> {
    let vertex = super::signature(&layout.osg1)?;
    let primitive = super::signature(&layout.psg1)?;
    let wanted = match ps {
        Some(ps) => {
            let c = Container::parse(ps)?;
            match c.part(FourCC::ISG1) {
                Some(part) => super::signature(part.data)?,
                None => Vec::new(),
            }
        }
        None => Vec::new(),
    };
    build(layout, vertex, &primitive, &wanted)
}

/// Where an output's value comes from: byte `at` of its vertex (`false`)
/// or of its primitive past the indices (`true`).
struct Source {
    primitive: bool,
    at: u32,
}

fn build(
    layout: &MeshOut,
    vertex: Vec<SigElement>,
    primitive: &[SigElement],
    ps_inputs: &[SigElement],
) -> Result<Vec<u8>, ShaderError> {
    let unsupported = |what| ShaderError::Unsupported { offset: 0, what };
    if vertex.len() != layout.vertex_at.len() || primitive.len() != layout.primitive_at.len() {
        return Err(unsupported("a mesh layout that does not match its signatures"));
    }
    if vertex.iter().any(|e| e.row.is_none()) {
        return Err(unsupported("a mesh vertex output without a register"));
    }
    if layout.max_primitives == 0 {
        return Err(unsupported("a mesh program without primitives"));
    }
    let mut outputs = Vec::new();
    let mut sources = Vec::new();
    for (e, &at) in vertex.iter().zip(&layout.vertex_at) {
        // Keep system values (e.g. SV_Position) and vertex outputs actually read by the pixel shader.
        let used = e.kind != 0
            || ps_inputs.iter().any(|p| p.name.eq_ignore_ascii_case(&e.name) && p.index == e.index);
        if !used {
            continue;
        }
        outputs.push(SigElement {
            usage: (1 << e.cols) - 1,
            ..e.clone()
        });
        sources.push(Source { primitive: false, at });
    }
    // A per-primitive output goes where the pixel shader reads it; one the
    // pixel shader does not read is not drawn with.
    for (p, &at) in primitive.iter().zip(&layout.primitive_at) {
        if matches!(p.kind, 4 | 5) {
            return Err(unsupported("a per-primitive render-target or viewport index"));
        }
        let Some(e) = ps_inputs
            .iter()
            .find(|e| e.name.eq_ignore_ascii_case(&p.name) && e.index == p.index && e.row.is_some())
        else {
            continue;
        };
        let clash = outputs.iter().any(|o| {
            o.row == e.row && o.col < e.col + p.cols && e.col < o.col + o.cols
        });
        if clash || e.cols < p.cols {
            return Err(unsupported(
                "a per-primitive output whose pixel shader register a vertex output takes",
            ));
        }
        outputs.push(SigElement {
            row: e.row,
            col: e.col,
            interp: 1,
            usage: (1 << p.cols) - 1,
            ..p.clone()
        });
        sources.push(Source { primitive: true, at });
    }

    let mut s = Shader::new(false);
    let system = |name: &str, kind, row| SigElement {
        name: name.into(),
        index: 0,
        kind,
        comp: 5,
        interp: 0,
        row: Some(row),
        col: 0,
        cols: 1,
        usage: 1,
        half: false,
    };
    s.inputs = vec![system("SV_VertexID", 1, 0), system("SV_InstanceID", 2, 1)];
    s.outputs = outputs;

    let b = s.entry;
    let load_idx = s.m.new_block();
    let chk12 = s.m.new_block();
    let chk02 = s.m.new_block();
    let alive = s.m.new_block();
    let dead = s.m.new_block();

    let i32t = s.t.i32;
    let k = |s: &mut Shader, v: u32| s.m.i32(v);
    let mesh_in = s.root_srv_handle(super::SLOT_MESH_IN);
    let undef_i32 = s.m.undef(i32t);
    let align_4 = k(&mut s, 4);

    // Entry: load vertex/instance IDs and discard groups past the buffer cap early.
    let input = |s: &mut Shader, n: u32| {
        let args = [s.m.i32(n), s.m.i32(0), s.m.i8(0), s.m.undef(i32t)];
        s.op(b, "loadInput.i32", Attr::ReadNone, i32t, 4, &args)
    };
    let (id, group) = (input(&mut s, 0), input(&mut s, 1));
    let cap = k(&mut s, layout.groups_cap());
    let past = s.m.cmp(b, super::bitcode::pred::IUGE, group, cap);
    s.m.terminate(b, Term::CondBr(past, dead, load_idx));

    // Load all 3 primitive indices in one vector read (mask = 7) and early-cull degenerate/culled triangles.
    let three = k(&mut s, 3);
    let prim = s.m.bin(load_idx, Bin::UDiv, id, three);
    let corner = s.m.bin(load_idx, Bin::URem, id, three);
    let slot = k(&mut s, layout.group_bytes());
    let base = s.m.bin(load_idx, Bin::Mul, group, slot);
    let header = k(&mut s, super::shader::MESH_OUT_HEADER);
    let base = s.m.bin(load_idx, Bin::Add, base, header);
    let (first, pstride) = (k(&mut s, layout.primitives_at()), k(&mut s, layout.primitive_stride));
    let prim_at = s.m.bin(load_idx, Bin::Mul, prim, pstride);
    let prim_at = s.m.bin(load_idx, Bin::Add, prim_at, first);
    let prim_at = s.m.bin(load_idx, Bin::Add, prim_at, base);
    let mask3 = s.m.i8(7);
    let idx_vec = s.op(
        load_idx,
        "rawBufferLoad.f32",
        Attr::ReadOnly,
        s.t.res_ret,
        139,
        &[mesh_in, prim_at, undef_i32, mask3, align_4],
    );
    let f0 = s.m.extract(load_idx, idx_vec, 0);
    let f1 = s.m.extract(load_idx, idx_vec, 1);
    let f2 = s.m.extract(load_idx, idx_vec, 2);
    let i0 = s.m.cast(load_idx, super::bitcode::Cast::Bitcast, f0, i32t);
    let i1 = s.m.cast(load_idx, super::bitcode::Cast::Bitcast, f1, i32t);
    let i2 = s.m.cast(load_idx, super::bitcode::Cast::Bitcast, f2, i32t);
    let eq01 = s.m.cmp(load_idx, super::bitcode::pred::EQ, i0, i1);
    s.m.terminate(load_idx, Term::CondBr(eq01, dead, chk12));

    let eq12 = s.m.cmp(chk12, super::bitcode::pred::EQ, i1, i2);
    s.m.terminate(chk12, Term::CondBr(eq12, dead, chk02));

    let eq02 = s.m.cmp(chk02, super::bitcode::pred::EQ, i0, i2);
    s.m.terminate(chk02, Term::CondBr(eq02, dead, alive));

    // Alive triangle: select corner index and fetch only required vertex/primitive attributes as vec4.
    let one = k(&mut s, 1);
    let two = k(&mut s, 2);
    let is1 = s.m.cmp(alive, super::bitcode::pred::EQ, corner, one);
    let is2 = s.m.cmp(alive, super::bitcode::pred::EQ, corner, two);
    let idx01 = s.m.select(alive, is1, i1, i0);
    let index = s.m.select(alive, is2, i2, idx01);
    let index = {
        let last = k(&mut s, layout.max_vertices.saturating_sub(1));
        let v = s.op(alive, "binary.i32", Attr::ReadNone, i32t, 40, &[index, last]);
        s.m.tag(v, super::bitcode::Tag::Clamp);
        v
    };
    let vstride = k(&mut s, layout.vertex_stride);
    let vertex_at = s.m.bin(alive, Bin::Mul, index, vstride);
    let vertex_at = s.m.bin(alive, Bin::Add, vertex_at, base);

    for (out_id, source) in sources.iter().enumerate() {
        let (from, cols, float) = {
            let e = &s.outputs[out_id];
            (if source.primitive { prim_at } else { vertex_at }, e.cols, e.comp == 9)
        };
        let off = k(&mut s, source.at);
        let at = s.m.bin(alive, Bin::Add, from, off);
        let mask = s.m.i8((1u8 << cols) - 1);
        let vec = s.op(
            alive,
            "rawBufferLoad.f32",
            Attr::ReadOnly,
            s.t.res_ret,
            139,
            &[mesh_in, at, undef_i32, mask, align_4],
        );
        for col in 0..cols {
            let f = s.m.extract(alive, vec, u32::from(col));
            let (name, value) = if float {
                ("storeOutput.f32", f)
            } else {
                ("storeOutput.i32", s.m.cast(alive, super::bitcode::Cast::Bitcast, f, i32t))
            };
            let args = [k(&mut s, out_id as u32), k(&mut s, 0), s.m.i8(col), value];
            s.op(alive, name, Attr::NoUnwind, s.t.void, 5, &args);
        }
    }
    s.m.terminate(alive, Term::Ret);

    // Dead/culled triangle: emit NaN in SV_Position and zeros elsewhere with 0 attribute loads.
    let nan = s.m.f32(0);
    let zero_f = s.m.f32(0);
    let zero_i = k(&mut s, 0);
    for out_id in 0..s.outputs.len() {
        let (cols, float, is_pos) = {
            let e = &s.outputs[out_id];
            (e.cols, e.comp == 9, e.kind == 3)
        };
        for col in 0..cols {
            let (name, value) = if float {
                ("storeOutput.f32", if is_pos { nan } else { zero_f })
            } else {
                ("storeOutput.i32", zero_i)
            };
            let args = [k(&mut s, out_id as u32), k(&mut s, 0), s.m.i8(col), value];
            s.op(dead, name, Attr::NoUnwind, s.t.void, 5, &args);
        }
    }
    s.m.terminate(dead, Term::Ret);

    Ok(s.finish())
}