//! Spike (milestone 5, throwaway): a C interface over Formualizer 0.18.0, used as released.
//!
//! The shim holds a `formualizer::Workbook` (Formualizer's documented integration API over its engine) in the
//! interactive configuration (`WorkbookConfig::interactive()`: graph building deferred, unparsable formulas become
//! error values), changelog off, dates and times read as serial numbers. Parallel evaluation is on only with the
//! environment variable `FZ_PARALLEL=1` (read in `fz_new`).
//!
//! Rules of the interface:
//! - Only C types cross it: UTF-8 strings as pointer and length, zero-based rows and columns, kinds and error kinds
//!   as the byte values of Engine.Common's `CellKind` (0 empty, 1 number, 2 text, 3 logical, 4 error) and `ErrorKind`
//!   (0 none, 1 #NULL!, 2 #DIV/0!, 3 #VALUE!, 4 #REF!, 5 #NAME?, 6 #NUM!, 7 #N/A, 8 #SPILL!, 9 #CALC!).
//! - Every function returns 0 for success and a negative code for a failure: -1 a bad argument, -2 an engine error,
//!   -3 a Rust panic, caught here (no panic unwinds across the boundary).
//! - The text that `fz_get` returns is owned by the engine handle: it stays valid until the next call on the same
//!   handle, and the caller copies it and never frees it.
//! - Loading: values and formulas set before `fz_end_load` (or the first calculation or read) are collected and handed
//!   to Formualizer in bulk there (values with `Workbook::set_values` in blocks of equal-width rows, then the formula
//!   texts staged). The dependency graph is built at the first calculation, as in Formualizer's interactive mode.
#![allow(clippy::missing_safety_doc)]

use formualizer::eval::engine::named_range::{NameScope, NamedDefinition};
use formualizer::eval::engine::TemporalEgress;
use formualizer::parse::{ASTNode, ASTNodeType};
use formualizer::{ExcelError, ExcelErrorKind, LiteralValue, Workbook, WorkbookConfig};
use std::ffi::{c_char, c_void};
use std::panic::{AssertUnwindSafe, catch_unwind};

const OK: i32 = 0;
const BAD_ARGUMENT: i32 = -1;
const ENGINE_ERROR: i32 = -2;
const PANIC: i32 = -3;

const KIND_EMPTY: u8 = 0;
const KIND_NUMBER: u8 = 1;
const KIND_TEXT: u8 = 2;
const KIND_BOOL: u8 = 3;
const KIND_ERROR: u8 = 4;

/// Rows handed to `Workbook::set_values` per call while loading (bounds the temporary row vectors).
const LOAD_CHUNK_ROWS: usize = 65_536;
/// The most cells a padded load block may hold (see `finish_load`).
const MAX_PADDED_CELLS: usize = 8 * 1024 * 1024;

struct Shim {
    wb: Workbook,
    sheets: Vec<String>,
    loading: bool,
    /// Whether `prepare_graph_all` has run.
    graph_built: bool,
    /// per sheet: (row, col, value), zero-based, collected until the load ends (`finish_load`)
    pending_values: Vec<Vec<(u32, u32, LiteralValue)>>,
    /// per sheet: (row, col, formula text with '='), zero-based
    pending_formulas: Vec<Vec<(u32, u32, String)>>,
    /// the text of the last fz_get, owned here (see the module comment)
    text: String,
}

impl Shim {
    fn new() -> Self {
        let mut config = WorkbookConfig::interactive();
        config.eval.enable_parallel = std::env::var("FZ_PARALLEL").is_ok_and(|v| v == "1");
        config.eval.temporal_egress = TemporalEgress::Serial;
        // Formualizer caps one spill at 10,000 cells by default (SpillConfig::max_spill_cells, "small enough to avoid graph
        // blowups"); Excel caps a spill only by the sheet. The FILTER of formulas.xlsx spills 75,872 cells, so the cap is raised
        // to the largest value the setting holds (a documented setting, not a patch).
        config.eval.spill.max_spill_cells = u32::MAX;
        Shim {
            wb: Workbook::new_with_config(config),
            sheets: Vec::new(),
            loading: true,
            graph_built: false,
            pending_values: Vec::new(),
            pending_formulas: Vec::new(),
            text: String::new(),
        }
    }

    fn sheet(&self, index: i32) -> Option<&str> {
        usize::try_from(index).ok().and_then(|i| self.sheets.get(i)).map(String::as_str)
    }

    /// Hands everything collected during the load to Formualizer (once).
    fn finish_load(&mut self) -> Result<(), i32> {
        if !self.loading {
            return Ok(());
        }
        self.loading = false;
        let trace = std::env::var_os("FZ_TRACE").is_some();
        let started = std::time::Instant::now();
        for s in 0..self.sheets.len() {
            let name = self.sheets[s].clone();
            let mut values = std::mem::take(&mut self.pending_values[s]);
            values.sort_by_key(|&(r, c, _)| (r, c));
            let mut i = 0;
            while i < values.len() {
                let first_row = values[i].0;
                let end_row = first_row.saturating_add(LOAD_CHUNK_ROWS as u32);
                let mut rows: Vec<Vec<LiteralValue>> = Vec::new();
                while i < values.len() && values[i].0 < end_row {
                    let (r, c, _) = values[i];
                    let at = (r - first_row) as usize;
                    if rows.len() <= at {
                        rows.resize_with(at + 1, Vec::new);
                    }
                    let row = &mut rows[at];
                    if row.len() <= c as usize {
                        row.resize(c as usize + 1, LiteralValue::Empty);
                    }
                    row[c as usize] = std::mem::replace(&mut values[i].2, LiteralValue::Empty);
                    i += 1;
                }
                // Every row gets the same width: a ragged block (a row whose last cells are empty) takes Formualizer's
                // non-rectangular write path, whose cost grew with every block already written (quadratic in the
                // rows of the sheet; formulas-1m.xlsx took 380 s). Padding is bounded so that one far cell cannot make
                // a huge block of empty cells.
                let width = rows.iter().map(Vec::len).max().unwrap_or(0);
                if width.saturating_mul(rows.len()) <= MAX_PADDED_CELLS {
                    for row in &mut rows {
                        row.resize(width, LiteralValue::Empty);
                    }
                }
                let chunk_started = std::time::Instant::now();
                self.wb.set_values(&name, first_row + 1, 1, &rows).map_err(|_| ENGINE_ERROR)?;
                if trace {
                    eprintln!("fz-trace: {name} rows {} values {:.1} ms (since start {:.1} ms)", first_row + 1, chunk_started.elapsed().as_secs_f64() * 1e3, started.elapsed().as_secs_f64() * 1e3);
                }
            }
            if trace {
                eprintln!("fz-trace: {name} values done {:.1} ms", started.elapsed().as_secs_f64() * 1e3);
            }
            let formulas = std::mem::take(&mut self.pending_formulas[s]);
            if formulas.is_empty() {
                continue;
            }
            let max_row = formulas.iter().map(|f| f.0).max().unwrap_or(0) as usize + 1;
            let max_col = formulas.iter().map(|f| f.1).max().unwrap_or(0) as usize + 1;
            self.wb.ensure_sheet_capacity(&name, max_row, max_col);
            let engine = self.wb.engine_mut();
            for (r, c, text) in formulas {
                engine.stage_formula_text(&name, r + 1, c + 1, text);
            }
        }
        if trace {
            eprintln!("fz-trace: values and formulas handed over {:.1} ms", started.elapsed().as_secs_f64() * 1e3);
        }
        Ok(())
    }

    /// Hands the load over if that has not happened, then builds the dependency graph once (Formualizer's interactive
    /// mode defers it to here). Every call that reads or calculates goes through this.
    fn ready(&mut self) -> Result<(), i32> {
        self.finish_load()?;
        if self.graph_built {
            return Ok(());
        }
        self.graph_built = true;
        let started = std::time::Instant::now();
        self.wb.prepare_graph_all().map_err(|_| ENGINE_ERROR)?;
        if std::env::var_os("FZ_TRACE").is_some() {
            eprintln!("fz-trace: graph built {:.1} ms", started.elapsed().as_secs_f64() * 1e3);
        }
        Ok(())
    }
}

/// Runs `f` on the handle; a panic becomes PANIC, a null handle BAD_ARGUMENT.
fn with<F: FnOnce(&mut Shim) -> Result<i32, i32>>(e: *mut c_void, f: F) -> i32 {
    if e.is_null() {
        return BAD_ARGUMENT;
    }
    let shim = unsafe { &mut *(e as *mut Shim) };
    match catch_unwind(AssertUnwindSafe(|| f(shim))) {
        Ok(Ok(code)) | Ok(Err(code)) => code,
        Err(_) => PANIC,
    }
}

unsafe fn utf8<'a>(p: *const u8, len: usize) -> Result<&'a str, i32> {
    if p.is_null() {
        return if len == 0 { Ok("") } else { Err(BAD_ARGUMENT) };
    }
    std::str::from_utf8(unsafe { std::slice::from_raw_parts(p, len) }).map_err(|_| BAD_ARGUMENT)
}

fn coord(row: i32, col: i32) -> Result<(u32, u32), i32> {
    if row < 0 || col < 0 || row >= 1_048_576 || col >= 16_384 {
        return Err(BAD_ARGUMENT);
    }
    Ok((row as u32, col as u32))
}

fn error_from_byte(b: u8) -> ExcelErrorKind {
    match b {
        1 => ExcelErrorKind::Null,
        2 => ExcelErrorKind::Div,
        4 => ExcelErrorKind::Ref,
        5 => ExcelErrorKind::Name,
        6 => ExcelErrorKind::Num,
        7 => ExcelErrorKind::Na,
        8 => ExcelErrorKind::Spill,
        9 => ExcelErrorKind::Calc,
        _ => ExcelErrorKind::Value,
    }
}

/// Formualizer's error kinds as the harness's. Kinds the harness does not have: #N/IMPL! (a function or mode
/// Formualizer does not implement) is #NAME?, as Excel shows an unknown function; #CIRC! (a cycle) is #CALC!, the
/// harness's error for a cycle; #ERROR! and #CANCELLED! are #VALUE!.
fn error_to_byte(k: ExcelErrorKind) -> u8 {
    match k {
        ExcelErrorKind::Null => 1,
        ExcelErrorKind::Div => 2,
        ExcelErrorKind::Value => 3,
        ExcelErrorKind::Ref => 4,
        ExcelErrorKind::Name | ExcelErrorKind::NImpl => 5,
        ExcelErrorKind::Num => 6,
        ExcelErrorKind::Na => 7,
        ExcelErrorKind::Spill => 8,
        ExcelErrorKind::Calc | ExcelErrorKind::Circ => 9,
        _ => 3,
    }
}

/// A value as (kind, number, error byte); a text's string is left to the caller.
fn classify(v: &LiteralValue) -> (u8, f64, u8) {
    match v {
        LiteralValue::Empty | LiteralValue::Pending => (KIND_EMPTY, 0.0, 0),
        LiteralValue::Int(i) => (KIND_NUMBER, *i as f64, 0),
        LiteralValue::Number(n) => (KIND_NUMBER, *n, 0),
        LiteralValue::Text(_) => (KIND_TEXT, 0.0, 0),
        LiteralValue::Boolean(b) => (KIND_BOOL, if *b { 1.0 } else { 0.0 }, 0),
        LiteralValue::Error(e) => (KIND_ERROR, 0.0, error_to_byte(e.kind)),
        // an array in a cell is shown by its top-left value (the spill puts the rest into the neighbours)
        LiteralValue::Array(a) => a.first().and_then(|r| r.first()).map(classify).unwrap_or((KIND_EMPTY, 0.0, 0)),
        other => match other.as_serial_number() {
            Some(n) => (KIND_NUMBER, n, 0),
            None => (KIND_ERROR, 0.0, 3),
        },
    }
}

fn top_left(v: &LiteralValue) -> &LiteralValue {
    match v {
        LiteralValue::Array(a) => a.first().and_then(|r| r.first()).map(top_left).unwrap_or(&LiteralValue::Empty),
        other => other,
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn fz_new() -> *mut c_void {
    match catch_unwind(Shim::new) {
        Ok(shim) => Box::into_raw(Box::new(shim)) as *mut c_void,
        Err(_) => std::ptr::null_mut(),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn fz_free(engine: *mut c_void) {
    if engine.is_null() {
        return;
    }
    let _ = catch_unwind(AssertUnwindSafe(|| drop(unsafe { Box::from_raw(engine as *mut Shim) })));
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn fz_add_sheet(e: *mut c_void, name: *const u8, len: usize) -> i32 {
    with(e, |s| {
        let name = unsafe { utf8(name, len) }?.to_string();
        s.wb.add_sheet(&name).map_err(|_| ENGINE_ERROR)?;
        s.sheets.push(name);
        s.pending_values.push(Vec::new());
        s.pending_formulas.push(Vec::new());
        Ok(OK)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn fz_set_value(
    e: *mut c_void, sheet: i32, row: i32, col: i32, kind: u8, number: f64, text: *const u8, len: usize, error: u8,
) -> i32 {
    with(e, |s| {
        let (r, c) = coord(row, col)?;
        let value = match kind {
            KIND_EMPTY => LiteralValue::Empty,
            KIND_NUMBER => LiteralValue::Number(number),
            KIND_TEXT => LiteralValue::Text(unsafe { utf8(text, len) }?.to_string()),
            KIND_BOOL => LiteralValue::Boolean(number != 0.0),
            KIND_ERROR => LiteralValue::Error(ExcelError::new(error_from_byte(error))),
            _ => return Err(BAD_ARGUMENT),
        };
        let name = s.sheet(sheet).ok_or(BAD_ARGUMENT)?.to_string();
        if s.loading {
            s.pending_values[sheet as usize].push((r, c, value));
            return Ok(OK);
        }
        s.wb.set_value(&name, r + 1, c + 1, value).map_err(|_| ENGINE_ERROR)?;
        Ok(OK)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn fz_set_formula(e: *mut c_void, sheet: i32, row: i32, col: i32, formula: *const u8, len: usize) -> i32 {
    with(e, |s| {
        let (r, c) = coord(row, col)?;
        let text = unsafe { utf8(formula, len) }?;
        let text = if text.starts_with('=') { text.to_string() } else { format!("={text}") };
        let name = s.sheet(sheet).ok_or(BAD_ARGUMENT)?.to_string();
        if s.loading {
            s.pending_formulas[sheet as usize].push((r, c, text));
            return Ok(OK);
        }
        s.wb.set_formula(&name, r + 1, c + 1, &text).map_err(|_| ENGINE_ERROR)?;
        Ok(OK)
    })
}

/// A defined name: `name` is "Sheet!name" for a name local to a sheet, else global; `refers` is the formula text
/// (without '='). Defined as a named formula.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn fz_define_name(e: *mut c_void, name: *const u8, nlen: usize, refers: *const u8, rlen: usize) -> i32 {
    with(e, |s| {
        let name = unsafe { utf8(name, nlen) }?;
        let refers = unsafe { utf8(refers, rlen) }?;
        let ast = formualizer::parse::parser::parse(&format!("={}", refers.trim_start_matches('='))).map_err(|_| ENGINE_ERROR)?;
        let (scope, local) = match name.rsplit_once('!') {
            Some((sheet, local)) => {
                let sheet = sheet.trim_matches('\'');
                let id = s.wb.engine().sheet_id(sheet).ok_or(BAD_ARGUMENT)?;
                (NameScope::Sheet(id), local)
            }
            None => (NameScope::Workbook, name),
        };
        let definition = NamedDefinition::Formula { ast, dependencies: Vec::new(), range_deps: Vec::new() };
        s.wb.engine_mut().define_name(local, definition, scope).map_err(|_| ENGINE_ERROR)?;
        Ok(OK)
    })
}

/// Ends the load: every value and formula collected since `fz_new` is handed to Formualizer (values in blocks of rows,
/// formulas staged). The dependency graph is still built at the first calculation. Optional: the first calculation or
/// read ends the load too.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn fz_end_load(e: *mut c_void) -> i32 {
    with(e, |s| {
        s.finish_load()?;
        Ok(OK)
    })
}

/// The first call builds the dependency graph (and ends the load if `fz_end_load` was not called) and calculates every
/// formula. A later call calculates what is dirty and volatile (Formualizer's `evaluate_all`); the harness calls it
/// once per engine, after the load.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn fz_recalc_all(e: *mut c_void) -> i32 {
    with(e, |s| {
        s.ready()?;
        let started = std::time::Instant::now();
        s.wb.evaluate_all().map_err(|_| ENGINE_ERROR)?;
        if std::env::var_os("FZ_TRACE").is_some() {
            eprintln!("fz-trace: evaluate_all {:.1} ms", started.elapsed().as_secs_f64() * 1e3);
        }
        Ok(OK)
    })
}

/// What the edits since the last calculation made dirty, and the volatile cells.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn fz_recalc(e: *mut c_void) -> i32 {
    with(e, |s| {
        s.ready()?;
        s.wb.evaluate_all().map_err(|_| ENGINE_ERROR)?;
        Ok(OK)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn fz_get(
    e: *mut c_void, sheet: i32, row: i32, col: i32, kind: *mut u8, number: *mut f64, text: *mut *const u8, len: *mut usize, error: *mut u8,
) -> i32 {
    if kind.is_null() || number.is_null() || text.is_null() || len.is_null() || error.is_null() {
        return BAD_ARGUMENT;
    }
    with(e, |s| {
        let (r, c) = coord(row, col)?;
        s.ready()?;
        let name = s.sheet(sheet).ok_or(BAD_ARGUMENT)?;
        let v = s.wb.get_value(name, r + 1, c + 1).unwrap_or(LiteralValue::Empty);
        let (k, n, err) = classify(&v);
        s.text.clear();
        if let LiteralValue::Text(t) = top_left(&v) {
            s.text.push_str(t);
        }
        unsafe {
            *kind = k;
            *number = n;
            *error = err;
            *text = s.text.as_ptr();
            *len = s.text.len();
        }
        Ok(OK)
    })
}

/// Kinds and numbers of a rectangle, row by row. A logical's number is 1 or 0, an error's number is its error byte;
/// a text has kind 2 and its string is read with fz_get.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn fz_read_range(e: *mut c_void, sheet: i32, row: i32, col: i32, rows: i32, cols: i32, kinds: *mut u8, numbers: *mut f64) -> i32 {
    if kinds.is_null() || numbers.is_null() || rows < 0 || cols < 0 {
        return BAD_ARGUMENT;
    }
    with(e, |s| {
        let (r, c) = coord(row, col)?;
        if rows == 0 || cols == 0 {
            return Ok(OK);
        }
        coord(row + rows - 1, col + cols - 1)?;
        s.ready()?;
        let name = s.sheet(sheet).ok_or(BAD_ARGUMENT)?;
        let n = rows as usize * cols as usize;
        let kinds = unsafe { std::slice::from_raw_parts_mut(kinds, n) };
        let numbers = unsafe { std::slice::from_raw_parts_mut(numbers, n) };
        let grid = s.wb.engine().get_range_values(name, r + 1, c + 1, r + rows as u32, c + cols as u32);
        for (i, line) in grid.iter().enumerate().take(rows as usize) {
            for j in 0..cols as usize {
                let (k, x, err) = line.get(j).map(classify).unwrap_or((KIND_EMPTY, 0.0, 0));
                let at = i * cols as usize + j;
                kinds[at] = k;
                numbers[at] = if k == KIND_ERROR { err as f64 } else { x };
            }
        }
        Ok(OK)
    })
}

/// 1 when Formualizer computes the cell's formula, 0 when it does not. 0 means one of:
/// - the cell has no formula tree;
/// - Formualizer could not parse the formula text: under the interactive configuration's `CoerceToError` policy the
///   tree is then the literal #ERROR! "Malformed formula" (the cell reads #VALUE!), and the engine lists the cell in
///   `formula_parse_diagnostics`; either sign counts, as long as the tree is still that literal (a cell set to a
///   good formula later is computed again);
/// - the formula calls a function Formualizer's registry does not know;
/// - the value is #N/IMPL (a function or mode Formualizer has not implemented).
/// Asked for formula cells.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn fz_computes(e: *mut c_void, sheet: i32, row: i32, col: i32) -> i32 {
    with(e, |s| {
        let (r, c) = coord(row, col)?;
        s.ready()?;
        let name = s.sheet(sheet).ok_or(BAD_ARGUMENT)?;
        let engine = s.wb.engine();
        let Some((ast, value)) = engine.get_cell(name, r + 1, c + 1) else { return Ok(0) };
        let Some(ast) = ast else { return Ok(0) };
        if let ASTNodeType::Literal(LiteralValue::Error(err)) = &ast.node_type
            && err.kind == ExcelErrorKind::Error
        {
            let coerced = err.message().is_some_and(|m| m.starts_with("Malformed formula"));
            let listed = engine
                .formula_parse_diagnostics()
                .iter()
                .any(|d| d.sheet == name && d.row == r + 1 && d.col == c + 1);
            if coerced || listed {
                return Ok(0);
            }
        }
        if let Some(LiteralValue::Error(err)) = value.as_ref().map(top_left)
            && err.kind == ExcelErrorKind::NImpl
        {
            return Ok(0);
        }
        Ok(if all_functions_known(&ast) { 1 } else { 0 })
    })
}

fn all_functions_known(ast: &ASTNode) -> bool {
    match &ast.node_type {
        ASTNodeType::Function { name, args } => {
            formualizer::eval::function_registry::get("", name).is_some() && args.iter().all(all_functions_known)
        }
        ASTNodeType::Call { callee, args } => all_functions_known(callee) && args.iter().all(all_functions_known),
        ASTNodeType::UnaryOp { expr, .. } => all_functions_known(expr),
        ASTNodeType::BinaryOp { left, right, .. } => all_functions_known(left) && all_functions_known(right),
        ASTNodeType::Array(rows) => rows.iter().flatten().all(all_functions_known),
        ASTNodeType::Literal(_) | ASTNodeType::Reference { .. } | ASTNodeType::Omitted => true,
    }
}

static PROFILE: &std::ffi::CStr = if cfg!(debug_assertions) { c"debug" } else { c"release" };

#[unsafe(no_mangle)]
pub extern "C" fn fz_build_profile() -> *const c_char {
    PROFILE.as_ptr()
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::CStr;

    const NUMBER: u8 = 1;

    unsafe fn get_number(e: *mut c_void, sheet: i32, row: i32, col: i32) -> (i32, u8, f64) {
        let (mut kind, mut number, mut text, mut len, mut error) = (0u8, 0f64, std::ptr::null::<u8>(), 0usize, 0u8);
        let rc = unsafe { fz_get(e, sheet, row, col, &mut kind, &mut number, &mut text, &mut len, &mut error) };
        (rc, kind, number)
    }

    #[test]
    fn two_cells_recalc_full_and_incremental() {
        unsafe {
            let e = fz_new();
            assert!(!e.is_null(), "fz_new gave no engine");
            assert_eq!(fz_add_sheet(e, b"Sheet1".as_ptr(), 6), 0);
            // A1 = 2, B1 = A1*3 (zero-based row 0, columns 0 and 1)
            assert_eq!(fz_set_value(e, 0, 0, 0, NUMBER, 2.0, std::ptr::null(), 0, 0), 0);
            assert_eq!(fz_set_formula(e, 0, 0, 1, b"A1*3".as_ptr(), 4), 0);
            assert_eq!(fz_recalc_all(e), 0);
            assert_eq!(get_number(e, 0, 0, 1), (0, NUMBER, 6.0));
            assert_eq!(fz_set_value(e, 0, 0, 0, NUMBER, 5.0, std::ptr::null(), 0, 0), 0);
            assert_eq!(fz_recalc(e), 0);
            assert_eq!(get_number(e, 0, 0, 1), (0, NUMBER, 15.0));
            fz_free(e);
        }
    }

    #[test]
    fn ragged_rows_and_an_ended_load_read_back() {
        unsafe {
            let e = fz_new();
            assert_eq!(fz_add_sheet(e, b"Sheet1".as_ptr(), 6), 0);
            // A1 = 1; A2 = 2, C2 = 3 (row 2 is wider than row 1); D1 = A1+C2
            assert_eq!(fz_set_value(e, 0, 0, 0, NUMBER, 1.0, std::ptr::null(), 0, 0), 0);
            assert_eq!(fz_set_value(e, 0, 1, 0, NUMBER, 2.0, std::ptr::null(), 0, 0), 0);
            assert_eq!(fz_set_value(e, 0, 1, 2, NUMBER, 3.0, std::ptr::null(), 0, 0), 0);
            assert_eq!(fz_set_formula(e, 0, 0, 3, b"A1+C2".as_ptr(), 5), 0);
            assert_eq!(fz_end_load(e), 0);
            assert_eq!(fz_recalc_all(e), 0);
            assert_eq!(get_number(e, 0, 0, 0), (0, NUMBER, 1.0));
            assert_eq!(get_number(e, 0, 1, 2), (0, NUMBER, 3.0));
            assert_eq!(get_number(e, 0, 0, 3), (0, NUMBER, 4.0));
            // the padding wrote empty cells, not zeros
            assert_eq!(get_number(e, 0, 0, 2).1, KIND_EMPTY);
            fz_free(e);
        }
    }

    #[test]
    fn a_formula_formualizer_cannot_parse_or_whose_function_it_lacks_is_not_computed() {
        unsafe {
            let e = fz_new();
            assert_eq!(fz_add_sheet(e, b"Sheet1".as_ptr(), 6), 0);
            assert_eq!(fz_set_value(e, 0, 0, 0, NUMBER, 2.0, std::ptr::null(), 0, 0), 0);
            // B1 = A1*3 (computed), C1 = 1+ (does not parse), D1 = NOSUCHFUNCTION(A1) (unknown function)
            assert_eq!(fz_set_formula(e, 0, 0, 1, b"A1*3".as_ptr(), 4), 0);
            assert_eq!(fz_set_formula(e, 0, 0, 2, b"1+".as_ptr(), 2), 0);
            assert_eq!(fz_set_formula(e, 0, 0, 3, b"NOSUCHFUNCTION(A1)".as_ptr(), 18), 0);
            assert_eq!(fz_end_load(e), 0);
            assert_eq!(fz_recalc_all(e), 0);
            assert_eq!(fz_computes(e, 0, 0, 1), 1, "a normal formula is computed");
            assert_eq!(fz_computes(e, 0, 0, 2), 0, "a formula that does not parse is not computed");
            assert_eq!(fz_computes(e, 0, 0, 3), 0, "a formula with an unknown function is not computed");
            // the same after the load: a formula set later that does not parse
            assert_eq!(fz_set_formula(e, 0, 1, 1, b"(A1".as_ptr(), 3), 0);
            assert_eq!(fz_recalc(e), 0);
            assert_eq!(fz_computes(e, 0, 1, 1), 0, "a formula set after the load that does not parse is not computed");
            // and a cell that did not parse at the load and was set to a good formula is computed again
            assert_eq!(fz_set_formula(e, 0, 0, 2, b"A1+1".as_ptr(), 4), 0);
            assert_eq!(fz_recalc(e), 0);
            assert_eq!(fz_computes(e, 0, 0, 2), 1, "a repaired formula is computed");
            fz_free(e);
        }
    }

    #[test]
    fn the_test_build_reports_its_profile() {
        let p = unsafe { CStr::from_ptr(fz_build_profile()) }.to_str().unwrap();
        assert_eq!(p, "release", "cargo test --release must report the release profile");
    }
}
