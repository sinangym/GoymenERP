from openpyxl.styles import Font, PatternFill, Alignment, Border, Side
from openpyxl.worksheet.datavalidation import DataValidation
from openpyxl.formatting.rule import FormulaRule
from openpyxl.utils import get_column_letter

F = "Arial"
BASE = Font(name=F, size=10)
BOLD = Font(name=F, size=10, bold=True)
HEAD = Font(name=F, size=10, bold=True, color="FFFFFF")
TITLE = Font(name=F, size=14, bold=True)
EX = Font(name=F, size=10, italic=True, color="7F7F7F")
HEAD_FILL = PatternFill("solid", fgColor="1F4E78")
CALC_FILL = PatternFill("solid", fgColor="EDEDED")
EX_FILL = PatternFill("solid", fgColor="FFF2CC")
REQ_FILL = PatternFill("solid", fgColor="DDEBF7")
RED_FILL = PatternFill("solid", fgColor="F8CBAD")
ORANGE_FILL = PatternFill("solid", fgColor="FCE4D6")
GREEN_FILL = PatternFill("solid", fgColor="E2EFDA")
GREY_FILL = PatternFill("solid", fgColor="BFBFBF")
THIN = Side(style="thin", color="BFBFBF")
BORDER = Border(left=THIN, right=THIN, top=THIN, bottom=THIN)
WRAP = Alignment(wrap_text=True, vertical="top")


def header(ws, row, cols):
    """cols: list of (title, width, kind) kind in req/opt/calc"""
    for i, (title, width, kind) in enumerate(cols, start=1):
        c = ws.cell(row=row, column=i, value=title)
        c.font = HEAD
        c.fill = HEAD_FILL
        c.alignment = Alignment(wrap_text=True, vertical="center")
        c.border = BORDER
        ws.column_dimensions[get_column_letter(i)].width = width
    ws.row_dimensions[row].height = 42
    ws.freeze_panes = ws.cell(row=row + 1, column=1)


def style_body(ws, first, last, cols):
    for r in range(first, last + 1):
        for i, (_, _, kind) in enumerate(cols, start=1):
            c = ws.cell(row=r, column=i)
            c.font = BASE
            c.border = BORDER
            if kind == "calc":
                c.fill = CALC_FILL
            elif kind == "req":
                c.fill = REQ_FILL


def example_row(ws, row, ncols):
    for i in range(1, ncols + 1):
        c = ws.cell(row=row, column=i)
        c.font = EX
        c.fill = EX_FILL


def list_dv(ws, rng, source, prompt=None, allow_blank=True, error=None):
    dv = DataValidation(type="list", formula1=source, allow_blank=allow_blank, showDropDown=False)
    dv.error = error or "Listeden seçin."
    dv.errorTitle = "Geçersiz değer"
    dv.showErrorMessage = True
    if prompt:
        dv.prompt = prompt
        dv.showInputMessage = True
    ws.add_data_validation(dv)
    dv.add(rng)
    return dv


def custom_dv(ws, rng, formula, error, prompt=None):
    dv = DataValidation(type="custom", formula1=formula, allow_blank=True)
    dv.error = error
    dv.errorTitle = "Geçersiz değer"
    dv.showErrorMessage = True
    if prompt:
        dv.prompt = prompt
        dv.showInputMessage = True
    ws.add_data_validation(dv)
    dv.add(rng)
    return dv


def len_dv(ws, rng, maxlen, what):
    dv = DataValidation(type="textLength", operator="lessThanOrEqual", formula1=str(maxlen), allow_blank=True)
    dv.error = f"{what} en çok {maxlen} karakter olabilir."
    dv.errorTitle = "Çok uzun"
    dv.showErrorMessage = True
    ws.add_data_validation(dv)
    dv.add(rng)


def flag_cf(ws, rng, first_cell, fill=RED_FILL):
    ws.conditional_formatting.add(rng, FormulaRule(formula=[f'LEN({first_cell})>0'], fill=fill))


def severity_cf(ws, rng, first_cell):
    """Kontrol hücresi: her mesaj '; ' ile biter. Uyarı/Bilgi olmayan en az bir mesaj varsa kırmızı, yalnız Uyarı/Bilgi varsa turuncu."""
    c = first_cell
    msgs = f'(LEN({c})-LEN(SUBSTITUTE({c},"; ","")))/2'
    warns = f'(LEN({c})-LEN(SUBSTITUTE({c},"Uyarı:","")))/6+(LEN({c})-LEN(SUBSTITUTE({c},"Bilgi:","")))/6'
    ws.conditional_formatting.add(rng, FormulaRule(formula=[f'AND(LEN({c})>0,{msgs}>{warns})'], fill=RED_FILL))
    ws.conditional_formatting.add(rng, FormulaRule(formula=[f'AND(LEN({c})>0,{msgs}<={warns})'], fill=ORANGE_FILL))


def text_sheet(ws, title, lines, width=130):
    ws.column_dimensions["A"].width = width
    ws["A1"] = title
    ws["A1"].font = TITLE
    r = 3
    for line in lines:
        c = ws.cell(row=r, column=1, value=line)
        if line.startswith("## "):
            c.value = line[3:]
            c.font = Font(name=F, size=11, bold=True, color="1F4E78")
        else:
            c.font = BASE
        c.alignment = Alignment(wrap_text=True, vertical="top")
        r += 1
    return r


def legend_table(ws, start_row, rows, widths=(28, 100)):
    ws.column_dimensions["A"].width = max(ws.column_dimensions["A"].width or 0, widths[0])
    for i, row in enumerate(rows):
        for j, v in enumerate(row):
            c = ws.cell(row=start_row + i, column=1 + j, value=v)
            c.font = BOLD if i == 0 else BASE
            c.alignment = WRAP
            c.border = BORDER
            if i == 0:
                c.fill = REQ_FILL
    return start_row + len(rows)
