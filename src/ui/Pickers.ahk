; Dark font and color pickers for the settings window, in place of the light Windows dialogs
class Pickers {
    ;## Shared dialog parts

    ; Window that owns a dialog opened from Hwnd: its top-level window (pages are child windows)
    static Root(Hwnd) => Hwnd ? DllCall("GetAncestor", "Ptr", Hwnd, "UInt", 2, "Ptr") : 0 ; GA_ROOT

    static NewDialog(Owner, Title) {
        D := Gui("-MinimizeBox -MaximizeBox -DPIScale" (Owner ? " +Owner" Owner : " +AlwaysOnTop"), Title)
        Ui.Init(D)
        return D
    }

    ; Text button for a dialog; the primary one is filled with the accent color
    static Button(D, Name, Primary, OnClick) {
        b := D.Add("Button", Primary ? "Default" : "", Name)
        b.Spec := { Kind: "text", Primary: Primary, Bg: Ui.C.Back }
        Ui._Owner(b)
        b.OnEvent("Click", OnClick)
        return b
    }

    ; Shows D centered on its owner (disabled meanwhile) and waits until it's closed
    static Run(D, Owner, W, H, Focus := "") {
        Ui.Stack(D)
        Pos := ""
        if Owner {
            WinGetPos(&ox, &oy, &ow, &oh, "ahk_id " Owner)
            Pos := " x" (ox + (ow - Ui.S(W)) // 2) " y" (oy + (oh - Ui.S(H)) // 2)
            WinSetEnabled(false, "ahk_id " Owner)
        }
        D.Show(Pos " w" Ui.S(W) " h" Ui.S(H))
        if IsObject(Focus)
            Focus.Focus()
        WinWaitClose("ahk_id " D.Hwnd)
    }

    static Finish(D, Owner) {
        if Owner {
            WinSetEnabled(true, "ahk_id " Owner)
            WinActivate("ahk_id " Owner)
        }
        for Hwnd in D
            if Ui.Drawers.Has(Hwnd)
                Ui.Drawers.Delete(Hwnd)
        D.Destroy()
    }

    ;## Font picker

    ; Names of the installed font families, sorted, without the vertical "@" variants
    static FontNames() {
        static Names := ""
        if IsObject(Names)
            return Names
        static Proc := CallbackCreate(EnumProc, "F", 4)
        Found := Map()
        Found.CaseSense := false
        lf := Buffer(92, 0)
        NumPut("UChar", 1, lf, 23) ; DEFAULT_CHARSET: every family once per charset
        hdc := DllCall("GetDC", "Ptr", 0, "Ptr")
        DllCall("EnumFontFamiliesExW", "Ptr", hdc, "Ptr", lf, "Ptr", Proc, "Ptr", ObjPtr(Found), "UInt", 0)
        DllCall("ReleaseDC", "Ptr", 0, "Ptr", hdc)
        List := ""
        for Name in Found
            List .= Name "`n"
        Names := StrSplit(Sort(RTrim(List, "`n")), "`n")
        return Names

        EnumProc(lpelfe, lpntme, FontType, lParam) {
            Name := StrGet(lpelfe + 28, 32)
            if (Name != "" && SubStr(Name, 1, 1) != "@")
                ObjFromPtrAddRef(lParam)[Name] := true
            return 1
        }
    }

    ; Lists the installed fonts, each shown in its own typeface, with a search field and a preview.
    ; Returns the chosen font name, or "" when cancelled
    static Font(From, Current, Sample := "Character Name") {
        Owner := Pickers.Root(From)
        All := Pickers.FontNames(), Rows := [], Chosen := "", Done := false
        D := Pickers.NewDialog(Owner, "Choose a font")
        W := 480
        Search := Ui.Field(D, "", (*) => Fill(), Ui.C.Back)
        SendMessage(0x1501, 1, StrPtr("Search fonts"), Search) ; EM_SETCUEBANNER
        Ui.MoveField(Search, 24, 20, W - 48, 32)
        LV := Ui.List(D, ["Font"], (Row) => Row > Rows.Length ? "" : [DrawName.Bind(Rows[Row])], 36)
        Ui.Move(LV, 24, 64, W - 48, 300)
        Ui.SetColumns(LV, [W - 48 - 22])
        LV.OnEvent("ItemSelect", (*) => Preview.Redraw())
        LV.OnEvent("DoubleClick", (*) => Close(true))
        Card := Ui.Card(D)
        Ui.Move(Card, 24, 376, W - 48, 72)
        Preview := D.Add("Text")
        Ui.Paint(Preview, PaintPreview)
        Ui.Move(Preview, 25, 377, W - 50, 70)
        Ok := Pickers.Button(D, "OK", true, (*) => Close(true))
        Cancel := Pickers.Button(D, "Cancel", false, (*) => Close(false))
        Ui.Move(Ok, W - 24 - 208, 464, 100, 32), Ui.Move(Cancel, W - 24 - 100, 464, 100, 32)
        D.OnEvent("Close", (*) => (Close(false), true))
        D.OnEvent("Escape", (*) => Close(false))
        Fill(Current)
        Pickers.Run(D, Owner, W, 518, Search)
        return Chosen

        Fill(Keep := "") {
            if (Keep = "") && (Row := LV.GetNext(0))
                Keep := Rows[Row]
            Query := Trim(Search.Value), Rows := []
            for Name in All
                if (Query = "" || InStr(Name, Query))
                    Rows.Push(Name)
            LV.Opt("-Redraw")
            LV.Delete()
            for i, Name in Rows {
                LV.Add(, Name)
                if (Name = Keep)
                    LV.Modify(i, "Select Focus Vis")
            }
            if (!LV.GetNext(0) && Rows.Length && Query != "")
                LV.Modify(1, "Select Focus Vis")
            LV.Opt("+Redraw")
            Preview.Redraw()
        }
        Selected() => (Row := LV.GetNext(0)) ? Rows[Row] : ""
        DrawName(Name, hdc, L, T, R, B) => Ui.Text(hdc, Name, L, T, R, B, Ui.C.Text, Ui.Font(Name, 11))
        PaintPreview(hdc, w, h, *) {
            Ui.Fill(hdc, 0, 0, w, h, Ui.C.Card)
            Name := Selected()
            if (Name = "")
                return Ui.Text(hdc, "Choose a font from the list", Ui.S(16), 0, w - Ui.S(16), h, Ui.C.Text2, Ui.Font(Ui.FontName, 10))
            Ui.Text(hdc, Sample, Ui.S(16), 0, w - Ui.S(16), h, "FAC57A", Ui.Font(Name, 16))
        }
        Close(Accept, *) {
            if Done
                return
            Done := true, Chosen := Accept ? Selected() : ""
            Pickers.Finish(D, Owner)
        }
    }

    ;## Color picker

    static HsvToRgb(H, S, V) {
        H := Mod(H, 360), C := V * S, X := C * (1 - Abs(Mod(H / 60, 2) - 1)), m := V - C
        i := Floor(H / 60)
        r := i = 0 || i = 5 ? C : i = 1 || i = 4 ? X : 0
        g := i = 1 || i = 2 ? C : i = 0 || i = 3 ? X : 0
        b := i = 3 || i = 4 ? C : i = 2 || i = 5 ? X : 0
        return [Round((r + m) * 255), Round((g + m) * 255), Round((b + m) * 255)]
    }

    ; [H, S, V]; KeepH is used as the hue of grays, which have none
    static RgbToHsv(r, g, b, KeepH := 0) {
        r /= 255, g /= 255, b /= 255
        Mx := Max(r, g, b), Mn := Min(r, g, b), d := Mx - Mn
        H := KeepH
        if (d > 0)
            H := Mx = r ? 60 * Mod((g - b) / d + 6, 6) : Mx = g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4)
        return [H, Mx = 0 ? 0 : d / Mx, Mx]
    }

    static Hex(Rgb) => Format("{:02x}{:02x}{:02x}", Rgb*)

    ; Vertical gradient from Top to Bottom ([r, g, b] each) over a rectangle, with GradientFill
    static Gradient(hdc, L, T, R, B, Top, Bottom) {
        static v := Buffer(32, 0), gr := Buffer(8, 0)
        NumPut("Int", L, "Int", T, "UShort", Top[1] << 8, "UShort", Top[2] << 8, "UShort", Top[3] << 8, "UShort", 0, v, 0)
        NumPut("Int", R, "Int", B, "UShort", Bottom[1] << 8, "UShort", Bottom[2] << 8, "UShort", Bottom[3] << 8, "UShort", 0, v, 16)
        NumPut("UInt", 0, "UInt", 1, gr)
        DllCall("msimg32\GradientFill", "Ptr", hdc, "Ptr", v, "UInt", 2, "Ptr", gr, "UInt", 1, "UInt", 1) ; GRADIENT_FILL_RECT_V
    }

    static Presets := ["FFFFFF", "C8C8C8", "8A8A8A", "494949", "1C1C1C", "000000", "FAC57A", "E36A0D", "FCE100", "6CCB5F"
                     , "4CC2FF", "2E6FD8", "9A5FD8", "E05FA8", "FF5F5F", "8B2E2E"]

    ; Saturation-value square, hue strip, hex and RGB fields and preset swatches.
    ; Returns RRGGBB (lowercase), or "" when cancelled
    static Color(From, Hex) {
        Owner := Pickers.Root(From)
        if !RegExMatch(Hex, "^[0-9A-Fa-f]{6}$")
            Hex := "FFFFFF"
        Old := StrLower(Hex), c := Integer("0x" Old)
        Hsv := Pickers.RgbToHsv(c >> 16, (c >> 8) & 0xFF, c & 0xFF)
        Chosen := "", Done := false, Loading := false
        D := Pickers.NewDialog(Owner, "Choose a color")
        W := 560

        SV := D.Add("Text", "+0x100") ; SS_NOTIFY, so it receives mouse clicks
        Ui.Paint(SV, PaintSV), Ui.Move(SV, 24, 24, 256, 256)
        Hue := D.Add("Text", "+0x100")
        Ui.Paint(Hue, PaintHue), Ui.Move(Hue, 292, 24, 28, 256)

        Sw := D.Add("Text")
        Ui.Paint(Sw, PaintSwatch), Ui.Move(Sw, 344, 24, 192, 56)
        Ui.Move(Ui.Label(D, "New", Ui.C.Text2, , 9), 344, 82, 96, 20)
        Ui.Move(Ui.Label(D, "Current", Ui.C.Text2, , 9, , "Right"), 440, 82, 96, 20)

        Fields := Map()
        y := 116
        for Key in ["Hex", "R", "G", "B"] {
            Ui.Move(Ui.Label(D, Key, Ui.C.Text2, , 10), 344, y + 4, 50, 24)
            f := Fields[Key] := Ui.Field(D, "", Typed.Bind(Key), Ui.C.Back)
            Ui.MoveField(f, 400, y, Key = "Hex" ? 136 : 80, 32)
            y += 42
        }

        Ui.Move(Ui.Label(D, "Presets", Ui.C.Text2, , 9), 24, 296, 200, 20)
        x := 24
        for p in Pickers.Presets {
            s := Ui.Swatch(D, StrLower(p), Preset.Bind(StrLower(p)), Ui.C.Back)
            Ui.Tip(D, s, "#" p)
            Ui.Move(s, x, 320, 26, 26), x += 32
        }

        Ok := Pickers.Button(D, "OK", true, (*) => Close(true))
        Cancel := Pickers.Button(D, "Cancel", false, (*) => Close(false))
        Ui.Move(Ok, W - 24 - 208, 370, 100, 32), Ui.Move(Cancel, W - 24 - 100, 370, 100, 32)
        D.OnEvent("Close", (*) => (Close(false), true))
        D.OnEvent("Escape", (*) => Close(false))
        Sync()
        Down := OnDown
        OnMessage(0x201, Down) ; WM_LBUTTONDOWN on the square or the strip starts a drag
        Pickers.Run(D, Owner, W, 424, Ok)
        OnMessage(0x201, Down, 0)
        return Chosen

        Rgb() => Pickers.HsvToRgb(Hsv[1], Hsv[2], Hsv[3])

        ; Shows the current color everywhere; Except is the field being typed in
        Sync(Except := "") {
            Loading := true
            v := Rgb()
            if (Except != "Hex")
                Fields["Hex"].Value := Pickers.Hex(v)
            for i, Key in ["R", "G", "B"]
                if (Except != Key)
                    Fields[Key].Value := v[i]
            Loading := false
            SV.Redraw(), Hue.Redraw(), Sw.Redraw()
        }

        Typed(Key, *) {
            if Loading
                return
            if (Key = "Hex") {
                t := Trim(Fields["Hex"].Value, " #")
                if !RegExMatch(t, "^[0-9A-Fa-f]{6}$")
                    return
                n := Integer("0x" t), v := [n >> 16, (n >> 8) & 0xFF, n & 0xFF]
            } else {
                v := []
                for k in ["R", "G", "B"] {
                    t := Trim(Fields[k].Value)
                    if !(IsInteger(t) && t >= 0 && t <= 255)
                        return
                    v.Push(t + 0)
                }
            }
            Hsv := Pickers.RgbToHsv(v[1], v[2], v[3], Hsv[1])
            Sync(Key)
        }

        Preset(p, *) {
            n := Integer("0x" p)
            Hsv := Pickers.RgbToHsv(n >> 16, (n >> 8) & 0xFF, n & 0xFF, Hsv[1])
            Sync()
        }

        OnDown(wParam, lParam, Msg, Hwnd) {
            if (Hwnd != SV.Hwnd && Hwnd != Hue.Hwnd)
                return
            SetTimer(Drag.Bind(Hwnd), -1)
            return 0
        }

        ; Follows the mouse until the button is released
        Drag(Hwnd) {
            pt := Buffer(8), rc := Buffer(16)
            DllCall("GetClientRect", "Ptr", Hwnd, "Ptr", rc)
            w := NumGet(rc, 8, "Int"), h := NumGet(rc, 12, "Int")
            Loop {
                DllCall("GetCursorPos", "Ptr", pt)
                DllCall("ScreenToClient", "Ptr", Hwnd, "Ptr", pt)
                x := Min(Max(NumGet(pt, 0, "Int"), 0), w - 1), y := Min(Max(NumGet(pt, 4, "Int"), 0), h - 1)
                if (Hwnd = SV.Hwnd)
                    Hsv[2] := x / (w - 1), Hsv[3] := 1 - y / (h - 1)
                else
                    Hsv[1] := Min(359.9, y / (h - 1) * 360)
                Sync()
                if !GetKeyState("LButton", "P") || Done
                    break
                Sleep(15)
            }
        }

        PaintSV(hdc, w, h, *) {
            Loop w {
                x := A_Index - 1
                Pickers.Gradient(hdc, x, 0, x + 1, h, Pickers.HsvToRgb(Hsv[1], x / (w - 1), 1), [0, 0, 0])
            }
            Cx := Round(Hsv[2] * (w - 1)), Cy := Round((1 - Hsv[3]) * (h - 1)), r := Ui.S(7)
            Ring(hdc, Cx, Cy, r, "000000"), Ring(hdc, Cx, Cy, r - 1, "FFFFFF"), Ring(hdc, Cx, Cy, r - 3, "000000")
        }

        PaintHue(hdc, w, h, *) {
            Stops := [[255, 0, 0], [255, 255, 0], [0, 255, 0], [0, 255, 255], [0, 0, 255], [255, 0, 255], [255, 0, 0]]
            Loop 6
                Pickers.Gradient(hdc, 0, h * (A_Index - 1) // 6, w, h * A_Index // 6, Stops[A_Index], Stops[A_Index + 1])
            y := Round(Hsv[1] / 360 * (h - 1))
            Ui.Fill(hdc, 0, y - 3, w, y + 3, "000000"), Ui.Fill(hdc, 1, y - 2, w - 1, y + 2, "FFFFFF")
        }

        PaintSwatch(hdc, w, h, *) {
            Ui.Fill(hdc, 0, 0, w, h, Ui.C.Back)
            Ui.RoundBox(hdc, 0, 0, w, h, Ui.S(4), Old, "555555")
            Ui.RoundBox(hdc, 0, 0, w // 2, h, Ui.S(4), Pickers.Hex(Rgb()), "555555")
            Ui.Fill(hdc, w // 2 - Ui.S(4), 1, w // 2, h - 1, Pickers.Hex(Rgb()))
        }

        Ring(hdc, Cx, Cy, r, Hex) {
            hPen := DllCall("CreatePen", "Int", 0, "Int", 1, "UInt", Ui.ColorRef(Hex), "Ptr")
            oPen := DllCall("SelectObject", "Ptr", hdc, "Ptr", hPen, "Ptr")
            oBrush := DllCall("SelectObject", "Ptr", hdc, "Ptr", DllCall("GetStockObject", "Int", 5, "Ptr"), "Ptr") ; NULL_BRUSH
            DllCall("Ellipse", "Ptr", hdc, "Int", Cx - r, "Int", Cy - r, "Int", Cx + r + 1, "Int", Cy + r + 1)
            DllCall("SelectObject", "Ptr", hdc, "Ptr", oPen), DllCall("SelectObject", "Ptr", hdc, "Ptr", oBrush)
            DllCall("DeleteObject", "Ptr", hPen)
        }

        Close(Accept, *) {
            if Done
                return
            Done := true, Chosen := Accept ? Pickers.Hex(Rgb()) : ""
            Pickers.Finish(D, Owner)
        }
    }
}
