"""Write answers into the official IMM 5476 (11-2025) PDF.

Acrobat Reader draws this static XFA form when the AcroForm value, a normal
appearance for each text box, and the XFA datasets packet all change, and the
file is saved as a full rewrite with the Reader security wrapper removed.
Radio buttons keep the appearance streams that shipped with the form.
NeedAppearances is left unset so Reader does not rebuild those circles and
drop the mark. Text widgets ship without an appearance, so this script draws
one. The drawn text is WinAnsi; the stored field value keeps the full string.

This script does not print field values. It does not draw the barcode and it
does not submit the form.
"""

from __future__ import annotations

import html
import json
import re
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict
from pathlib import Path

import pikepdf

TAG = re.compile(r"^[A-Za-z][A-Za-z0-9]*$")
STATE = re.compile(r"^\d+$")


def field_path(annot) -> str:
    chain = []
    node = annot
    seen = set()
    while node is not None and id(node) not in seen:
        seen.add(id(node))
        name = node.get("/T")
        if name is not None:
            chain.append(str(name))
        node = node.get("/Parent")
    return ".".join(reversed(chain))


def rich_body(text: str) -> str:
    safe = html.escape(text, quote=False)
    return (
        '<body xmlns="http://www.w3.org/1999/xhtml" xmlns:xfa="http://www.xfa.org/schema/xfa-data/1.0/">'
        '<p style="margin-top:0in;margin-bottom:0in;">'
        f"<span>{safe}</span></p></body>"
    )


def appearance_names(widget) -> list[str]:
    normal = widget.get("/AP", {}).get("/N", None)
    if not isinstance(normal, pikepdf.Dictionary):
        return []
    return [str(key) for key in normal.keys()]


def pdf_literal(text: str) -> str:
    encoded = text.encode("cp1252", errors="replace")
    pieces = []
    for byte in encoded:
        if byte in (ord("\\"), ord("("), ord(")")):
            pieces.append("\\" + chr(byte))
        elif byte < 32 or byte > 126:
            pieces.append(f"\\{byte:03o}")
        else:
            pieces.append(chr(byte))
    return "".join(pieces)


def add_appearance(pdf, widget, text: str) -> None:
    """Paint the value in the box. Text widgets ship without an appearance, and
    asking Reader to build one clears the radio marks."""
    rect = [float(number) for number in widget.get("/Rect", [])]
    if len(rect) != 4:
        return
    width = rect[2] - rect[0]
    height = rect[3] - rect[1]
    if width <= 1 or height <= 1:
        return
    size = 9
    baseline = max(2.0, (height - size * 0.72) / 2)
    content = f"BT /CourierNewPSMT {size:.2f} Tf 0 g 4 {baseline:.2f} Td ({pdf_literal(text)}) Tj ET"
    font = pdf.Root.AcroForm.DR.Font["/CourierNewPSMT"]
    stream = pikepdf.Stream(pdf, content.encode("ascii"))
    stream["/Type"] = pikepdf.Name("/XObject")
    stream["/Subtype"] = pikepdf.Name("/Form")
    stream["/FormType"] = 1
    stream["/BBox"] = pikepdf.Array([0, 0, width, height])
    stream["/Matrix"] = pikepdf.Array([1, 0, 0, 1, 0, 0])
    stream["/Resources"] = pikepdf.Dictionary({"/Font": pikepdf.Dictionary({"/CourierNewPSMT": font})})
    widget["/AP"] = pikepdf.Dictionary({"/N": stream})


def apply_text(pdf, widgets, value: str, rich: bool, label: str | None = None) -> bool:
    if not widgets:
        return False
    shown = label if label else value
    for widget in widgets:
        widget["/V"] = pikepdf.String(value)
        if rich:
            widget["/RV"] = pikepdf.String(rich_body(value))
        if str(widget.get("/FT", "")) in ("/Tx", "/Ch"):
            add_appearance(pdf, widget, shown)
    return True


def apply_mark(widgets, state: str) -> bool:
    """A checkbox whose own appearance is the on-state, rather than a radio parent."""
    token = "/" + state
    marked = False
    for widget in widgets:
        if token not in appearance_names(widget):
            continue
        widget["/AS"] = pikepdf.Name(token)
        widget["/V"] = pikepdf.Name(token)
        marked = True
    return marked


def apply_choice(widgets, state: str) -> bool:
    token = "/" + state
    target = None
    for widget in widgets:
        if token in appearance_names(widget):
            target = widget
            break
    if target is None:
        return False
    parent = target.get("/Parent")
    if parent is None:
        return False
    parent_id = parent.objgen
    parent["/V"] = pikepdf.Name(token)
    for widget in widgets:
        owner = widget.get("/Parent")
        if owner is None or owner.objgen != parent_id:
            continue
        widget["/AS"] = pikepdf.Name(token if token in appearance_names(widget) else "/Off")
    return True


def fill_replace(xml: str, tag: str, which: int, value: str) -> str | None:
    """Replace a node that already has a value, such as a checkbox stored as 0."""
    pattern = re.compile(
        rf"<{tag}(?=[\s/>])(?:\s[^>]*)?\s*/>|<{tag}(?=[\s/>])(?:\s[^>]*)?>[^<]*</{tag}\s*>",
        re.S,
    )
    matches = list(pattern.finditer(xml))
    if which < 0 or which >= len(matches):
        return None
    match = matches[which]
    safe = html.escape(value, quote=False)
    return xml[: match.start()] + f"<{tag}>{safe}</{tag}>" + xml[match.end() :]


def fill_empty(xml: str, tag: str, which: int, value: str) -> str | None:
    pattern = re.compile(
        rf"<{tag}(?=[\s/>])(?:\s[^>]*)?\s*/>|<{tag}(?=[\s/>])(?:\s[^>]*)?\s*>\s*</{tag}\s*>",
        re.S,
    )
    matches = list(pattern.finditer(xml))
    if which < 0 or which >= len(matches):
        return None
    match = matches[which]
    safe = html.escape(value, quote=False)
    return xml[: match.start()] + f"<{tag}>{safe}</{tag}>" + xml[match.end() :]


def fill_rich(xml: str, tag: str, which: int, value: str) -> str | None:
    pattern = re.compile(rf"<{tag}(?=[\s/>])[^>]*>.*?</{tag}\s*>", re.S)
    matches = list(pattern.finditer(xml))
    if which < 0 or which >= len(matches):
        return None
    match = matches[which]
    block = match.group(0)
    safe = html.escape(value, quote=False)
    updated, count = re.subn(
        r"<span\b[^>]*>.*?</span\s*>",
        f"<span>{safe}</span>",
        block,
        count=1,
        flags=re.S,
    )
    if count != 1:
        return None
    return xml[: match.start()] + updated + xml[match.end() :]


def apply_datasets(xml: str, operations: list[dict]) -> tuple[str, int]:
    skipped = 0
    for operation in operations:
        tag = str(operation.get("tag", ""))
        if not TAG.fullmatch(tag):
            skipped += 1
            continue
        try:
            which = int(operation.get("which", 0))
        except (TypeError, ValueError):
            skipped += 1
            continue
        value = operation.get("value")
        if not isinstance(value, str) or value == "":
            skipped += 1
            continue
        rich = bool(operation.get("rich"))
        if operation.get("replace"):
            updated = fill_replace(xml, tag, which, value)
        elif rich:
            updated = fill_rich(xml, tag, which, value)
        else:
            updated = fill_empty(xml, tag, which, value)
        if updated is None:
            skipped += 1
            continue
        xml = updated
    return xml, skipped


TOKEN = re.compile(
    r"<!--.*?-->|<!\[CDATA\[.*?\]\]>|<\?.*?\?>|<(/?)([A-Za-z_][\w:.-]*)([^<>]*?)(/?)\s*>",
    re.S,
)
NAME_ATTR = re.compile(r"""name\s*=\s*["']([^"']+)["']""")
PATH_PART = re.compile(r"^([A-Za-z_][\w]*)(?:\[(\d+)\])?$")
ALIASES = {
    "united states": "united states of america",
    "usa": "united states of america",
    "u.s.a.": "united states of america",
    "u.s.": "united states of america",
    "uk": "united kingdom",
    "great britain": "united kingdom",
    "south korea": "korea, republic of",
    "republic of korea": "korea, republic of",
}


def path_parts(path: str) -> list[tuple[str, int]] | None:
    parts = []
    for piece in str(path).split("/"):
        if piece == "":
            continue
        match = PATH_PART.fullmatch(piece)
        if match is None:
            return None
        parts.append((match.group(1), int(match.group(2) or 0)))
    return parts or None


def locate_tags(xml: str, parts: list[tuple[str, int]]) -> tuple[int, int] | None:
    """Span of the element whose tag path matches. Indexes disambiguate siblings."""
    stack: list[tuple[str, int, int]] = []
    counts: list[dict[str, int]] = [{}]
    for match in TOKEN.finditer(xml):
        if match.group(2) is None:
            continue
        tag = match.group(2).split(":")[-1]
        if match.group(1) == "/":
            if not stack:
                continue
            name, index, start = stack.pop()
            if len(counts) > 1:
                counts.pop()
            closed = [(item[0], item[1]) for item in stack] + [(name, index)]
            if name == tag and closed[-len(parts) :] == parts:
                return start, match.end()
            continue
        parent = counts[-1]
        parent[tag] = parent.get(tag, 0) + 1
        index = parent[tag] - 1
        start = match.start()
        if match.group(4) == "/":
            current = [(item[0], item[1]) for item in stack] + [(tag, index)]
            if current[-len(parts) :] == parts:
                return start, match.end()
            continue
        stack.append((tag, index, start))
        counts.append({})
    return None


def locate_named(xml: str, parts: list[tuple[str, int]]) -> tuple[int, int] | None:
    """Span of the element whose name= path matches. Used for template fields."""
    stack: list[tuple[str, int, int]] = []
    counts: list[dict[str, int]] = [{}]
    for match in TOKEN.finditer(xml):
        if match.group(2) is None:
            continue
        if match.group(1) == "/":
            if not stack:
                continue
            name, index, start = stack.pop()
            if len(counts) > 1:
                counts.pop()
            closed = [(item[0], item[1]) for item in stack if item[0]] + ([(name, index)] if name else [])
            if name and closed[-len(parts) :] == parts:
                return start, match.end()
            continue
        named = NAME_ATTR.search(match.group(3) or "")
        label = named.group(1) if named else ""
        if match.group(4) == "/" and not label:
            continue
        if not label:
            stack.append(("", -1, match.start()))
            counts.append({})
            continue
        parent = counts[-1]
        parent[label] = parent.get(label, 0) + 1
        index = parent[label] - 1
        if match.group(4) == "/":
            current = [(item[0], item[1]) for item in stack if item[0]] + [(label, index)]
            if current[-len(parts) :] == parts:
                return match.start(), match.end()
            continue
        stack.append((label, index, match.start()))
        counts.append({})
    return None


def lov_index(xml: str) -> dict[str, dict[str, str]]:
    """Display text and code, both lower-cased, to the list's stored code."""
    try:
        root = ET.fromstring(xml)
    except ET.ParseError:
        return {}
    lists: dict[str, dict[str, str]] = {}
    for node in root.iter("LOV"):
        for child in list(node):
            table: dict[str, str] = {}
            for item in list(child):
                code = (item.attrib.get("lic") or "").strip()
                label = (item.text or "").strip()
                if not code:
                    continue
                table[code.lower()] = code
                if label:
                    table[label.lower()] = code
            lists[child.tag] = table
    return lists


def resolve_lov(tables: dict[str, dict[str, str]], list_name: str, value: str) -> str | None:
    table = tables.get(list_name)
    if table is None:
        return None
    key = value.strip().lower()
    if key in table:
        return table[key]
    alias = ALIASES.get(key)
    if alias and alias in table:
        return table[alias]
    return None


def write_element_text(xml: str, start: int, end: int, value: str, replace: bool) -> str | None:
    chunk = xml[start:end]
    safe = html.escape(value, quote=False)
    stripped = chunk.rstrip()
    if stripped.endswith("/>"):
        name = re.match(r"<([A-Za-z_][\w:.-]*)", chunk)
        if name is None:
            return None
        head = stripped[: stripped.rfind("/")].rstrip()
        return xml[:start] + head + ">" + safe + "</" + name.group(1) + ">" + xml[end:]
    inner_open = chunk.find(">")
    inner_close = chunk.rfind("</")
    if inner_open < 0 or inner_close < 0 or inner_close <= inner_open:
        return None
    if chunk[inner_open + 1 : inner_close].strip() != "" and not replace:
        return None
    updated = chunk[: inner_open + 1] + safe + chunk[inner_close:]
    return xml[:start] + updated + xml[end:]


def apply_nodes(xml: str, nodes: list) -> tuple[str, int]:
    tables = lov_index(xml) if any(isinstance(item, dict) and item.get("lov") for item in nodes) else {}
    skipped = 0
    for item in nodes:
        if not isinstance(item, dict):
            skipped += 1
            continue
        parts = path_parts(str(item.get("path", "")))
        value = item.get("value")
        if parts is None or not isinstance(value, str) or value.strip() == "":
            skipped += 1
            continue
        stored = value.strip()
        lov = item.get("lov")
        if isinstance(lov, str) and lov:
            resolved = resolve_lov(tables, lov, stored)
            if resolved is None:
                skipped += 1
                continue
            stored = resolved
        span = locate_tags(xml, parts)
        if span is None:
            skipped += 1
            continue
        updated = write_element_text(xml, span[0], span[1], stored, bool(item.get("replace")))
        if updated is None:
            skipped += 1
            continue
        xml = updated
    return xml, skipped


def fill_template_span(chunk: str, value: str, kind: str) -> str | None:
    safe = html.escape(value, quote=False)
    if kind == "integer":
        if not re.fullmatch(r"\d+", value):
            return None
        end = chunk.find(">")
        if end < 0:
            return None
        return chunk[: end + 1] + "<value><integer>" + value + "</integer></value>" + chunk[end + 1 :]
    empty_date = re.search(r"<date(\s[^<>]*?)?\s*/>", chunk)
    empty_text = re.search(r"<text(\s[^<>]*?)?\s*/>", chunk)
    blank_text = re.search(r"<text(\s[^<>]*?)?>\s*</text>", chunk)
    if kind == "date" and empty_date:
        return chunk[: empty_date.start()] + "<date>" + safe + "</date>" + chunk[empty_date.end() :]
    if empty_text and kind != "date":
        attrs = empty_text.group(1) or ""
        return chunk[: empty_text.start()] + "<text" + attrs + ">" + safe + "</text>" + chunk[empty_text.end() :]
    if blank_text and kind != "date":
        attrs = blank_text.group(1) or ""
        return chunk[: blank_text.start()] + "<text" + attrs + ">" + safe + "</text>" + chunk[blank_text.end() :]
    if empty_date and kind == "date":
        return chunk[: empty_date.start()] + "<date>" + safe + "</date>" + chunk[empty_date.end() :]
    close = chunk.rfind("</")
    if close < 0:
        return None
    body = "<value><date>" + safe + "</date></value>" if kind == "date" else "<value><text>" + safe + "</text></value>"
    return chunk[:close] + body + chunk[close:]


def apply_fields(xml: str, fields: list) -> tuple[str, int]:
    skipped = 0
    for item in fields:
        if not isinstance(item, dict):
            skipped += 1
            continue
        parts = path_parts(str(item.get("path", "")))
        value = item.get("value")
        kind = item.get("kind") if isinstance(item.get("kind"), str) else "text"
        if parts is None or not isinstance(value, str) or value.strip() == "":
            skipped += 1
            continue
        span = locate_named(xml, parts)
        if span is None:
            skipped += 1
            continue
        updated = fill_template_span(xml[span[0] : span[1]], value.strip(), kind)
        if updated is None:
            skipped += 1
            continue
        xml = xml[: span[0]] + updated + xml[span[1] :]
    return xml, skipped


def write_form(blank: str, instruction: dict, output: str) -> int:
    pdf = pikepdf.open(blank, password="")
    widgets = defaultdict(list)
    for page in pdf.pages:
        for annot in page.get("/Annots", []):
            widgets[field_path(annot)].append(annot)

    skipped = 0
    for item in instruction.get("text", []):
        path = str(item.get("path", ""))
        value = item.get("value")
        if not path or not isinstance(value, str) or value == "":
            skipped += 1
            continue
        label = item.get("label")
        if not apply_text(pdf, widgets.get(path, []), value, bool(item.get("rich")), label if isinstance(label, str) else None):
            skipped += 1

    for item in instruction.get("check", []) or []:
        path = str(item.get("path", ""))
        state = str(item.get("state", ""))
        if not path or not STATE.fullmatch(state):
            skipped += 1
            continue
        if not apply_mark(widgets.get(path, []), state):
            skipped += 1

    for item in instruction.get("choice", []):
        path = str(item.get("path", ""))
        state = str(item.get("state", ""))
        if not path or not STATE.fullmatch(state):
            skipped += 1
            continue
        if not apply_choice(widgets.get(path, []), state):
            skipped += 1

    acro = pdf.Root.AcroForm
    xfa = acro.XFA
    for index in range(0, len(xfa), 2):
        part = str(xfa[index])
        if part == "datasets":
            xml = xfa[index + 1].read_bytes().decode("utf-8")
            xml, missed = apply_datasets(xml, list(instruction.get("datasets", [])))
            skipped += missed
            xml, missed = apply_nodes(xml, list(instruction.get("nodes") or []))
            skipped += missed
            xfa[index + 1].write(xml.encode("utf-8"))
        elif part == "template":
            fields = list(instruction.get("fields") or [])
            if not fields:
                continue
            xml = xfa[index + 1].read_bytes().decode("utf-8")
            xml, missed = apply_fields(xml, fields)
            skipped += missed
            xfa[index + 1].write(xml.encode("utf-8"))

    pdf.save(output)
    print(f"wrote skipped={skipped}")
    return 0


def main() -> int:
    if len(sys.argv) != 4:
        print("usage: fill_imm5476.py blank instruction output", file=sys.stderr)
        return 1
    blank, instruction_path, output = sys.argv[1:]
    try:
        instruction = json.loads(Path(instruction_path).read_text(encoding="utf-8"))
        if not isinstance(instruction, dict):
            print("unreadable instruction", file=sys.stderr)
            return 1
        return write_form(blank, instruction, output)
    except Exception as exc:
        print(type(exc).__name__, file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
