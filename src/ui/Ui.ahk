; Native UI toolkit for the settings window: Windows 11 dark colors, painted and custom-drawn
; controls, the Tabler icon font, tooltips, the color picker and hotkey recording.
; Windows created with it use -DPIScale; all sizes passed to these helpers are layout units (pixels at
; 96 DPI and zoom 1), scaled by Ui.S for the screen DPI and Ui.Zoom.
class Ui {
    static C := { Back: "202020", Card: "2B2B2B", CardBorder: "1D1D1D", Field: "2D2D2D", FieldBorder: "3A3A3A"
                , FieldLine: "8A8A8A", Hot: "323232", Pressed: "272727", NavHot: "292929", NavSel: "2D2D2D"
                , List: "1C1C1C", ListLine: "262626", ListSel: "2F3B45", Text: "FFFFFF", Text2: "9D9D9D"
                , Disabled: "5D5D5D", Accent: "4CC2FF", Online: "6CCB5F", Offline: "5A5A5A", Warn: "FCE100" }

    static FontName := "Segoe UI"
    static Drawers := Map(), Painters := Map(), Scrollers := Map(), Tips := Map(), TipTexts := [], FontCache := Map(), Draggers := Map()
    ; Window hwnd -> function(w, h) called with the new client size (pixels) whenever the window is resized
    static Sizers := Map()

    ; Size of the whole settings UI, text and layout alike, relative to the Windows defaults
    static Zoom := 1.2

    ; Layout units (96 DPI at zoom 1) to pixels, and back
    static S(Units) => Round(Units * A_ScreenDPI / 96 * Ui.Zoom)
    static Units(Px) => Px * 96 / A_ScreenDPI / Ui.Zoom

    ; Point size with the zoom applied, for Gui.SetFont
    static Pt(Pt) => Round(Pt * Ui.Zoom, 1)

    static ColorRef(Hex) {
        c := Integer("0x" Hex)
        return ((c & 0xFF) << 16) | (c & 0xFF00) | (c >> 16)
    }

    static Theme(Hwnd, Name) => DllCall("uxtheme\SetWindowTheme", "Ptr", Hwnd, "Str", Name, "Ptr", 0)

    static Move(Ctrl, X, Y, W, H) => Ctrl.Move(Ui.S(X), Ui.S(Y), Ui.S(W), Ui.S(H))

    ; Loads the Tabler icon font for this process only: from the exe resource when compiled, else from assets
    static LoadIconFont() {
        if (A_IsCompiled) {
            if !(hRes := DllCall("FindResource", "Ptr", 0, "Str", "TABLERICONS", "Ptr", 10, "Ptr")) ; RT_RCDATA
                return false
            Size := DllCall("SizeofResource", "Ptr", 0, "Ptr", hRes, "UInt")
            pData := DllCall("LockResource", "Ptr", DllCall("LoadResource", "Ptr", 0, "Ptr", hRes, "Ptr"), "Ptr")
            return DllCall("gdi32\AddFontMemResourceEx", "Ptr", pData, "UInt", Size, "Ptr", 0, "UInt*", 0, "Ptr")
        }
        return DllCall("gdi32\AddFontResourceEx", "Str", A_ScriptDir "\assets\icons\tabler-icons-subset.ttf", "UInt", 0x10, "Ptr", 0) ; FR_PRIVATE
    }

    static Font(Name, Pt, Weight := 400) {
        Key := Name "|" Pt "|" Weight
        if !Ui.FontCache.Has(Key)
            Ui.FontCache[Key] := DllCall("CreateFont", "Int", -Round(Pt * Ui.Zoom * A_ScreenDPI / 72), "Int", 0, "Int", 0, "Int", 0
                , "Int", Weight, "UInt", 0, "UInt", 0, "UInt", 0, "UInt", 1, "UInt", 0, "UInt", 0, "UInt", 5, "UInt", 0, "Str", Name, "Ptr")
        return Ui.FontCache[Key]
    }

    ;## Window setup

    ; Dark mode for this process's menus (including the tray menu) and scrollbars. Called once at
    ; startup. uxtheme ordinals 135 SetPreferredAppMode, 136 FlushMenuThemes; Windows 10 1903+
    static EnableDarkMenus() {
        try {
            hUxTheme := DllCall("LoadLibrary", "Str", "uxtheme", "Ptr")
            DllCall(DllCall("GetProcAddress", "Ptr", hUxTheme, "Ptr", 135, "Ptr"), "Int", 2) ; ForceDark
            DllCall(DllCall("GetProcAddress", "Ptr", hUxTheme, "Ptr", 136, "Ptr"))
        }
    }

    ; Dark title bar, background and the subclass that routes NM_CUSTOMDRAW to Ui.Drawers.
    ; A subclass callback runs immediately, unlike OnNotify, which AutoHotkey defers while the script is busy.
    static Init(GuiObj) {
        static Proc := CallbackCreate(ParentProc, , 6)
        GuiObj.BackColor := Ui.C.Back
        GuiObj.SetFont("s" Ui.Pt(10) " c" Ui.C.Text, Ui.FontName)
        try DllCall("dwmapi\DwmSetWindowAttribute", "Ptr", GuiObj.Hwnd, "Int", 20, "Int*", 1, "Int", 4) ; immersive dark mode
        DllCall("comctl32\SetWindowSubclass", "Ptr", GuiObj.Hwnd, "Ptr", Proc, "UPtr", 10, "Ptr", 0)

        ParentProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData) {
            if (uMsg = 0x4E && NumGet(lParam, 2 * A_PtrSize, "Int") = -109) { ; WM_NOTIFY, LVN_BEGINDRAG
                hCtrl := NumGet(lParam, 0, "Ptr")
                if Ui.Draggers.Has(hCtrl) {
                    SetTimer(ObjBindMethod(Ui, "_DragRows", hCtrl, NumGet(lParam, 3 * A_PtrSize, "Int") + 1), -1) ; NMLISTVIEW.iItem
                    return 0
                }
            }
            if (uMsg = 0x4E && NumGet(lParam, 2 * A_PtrSize, "Int") = -12) { ; WM_NOTIFY, NM_CUSTOMDRAW
                hCtrl := NumGet(lParam, 0, "Ptr")
                if Ui.Drawers.Has(hCtrl) {
                    try return Ui.Drawers[hCtrl].Call(hCtrl, lParam)
                    return 0
                }
            }
            if ((uMsg = 0x20A || uMsg = 0x115) && Ui.Scrollers.Has(hWnd)) { ; WM_MOUSEWHEEL, WM_VSCROLL
                try Ui.Scrollers[hWnd].OnScroll(uMsg, wParam)
                return 0
            }
            if (uMsg = 0x134) { ; WM_CTLCOLORLISTBOX: the open list of a drop-down
                DllCall("SetTextColor", "Ptr", wParam, "UInt", Ui.ColorRef(Ui.C.Text))
                DllCall("SetBkColor", "Ptr", wParam, "UInt", Ui.ColorRef(Ui.C.Field))
                return Ui.Brush(Ui.C.Field)
            }
            ; WM_SIZE, except minimizing (wParam 1). Handled here, not with the Gui Size event, because
            ; AutoHotkey holds that event back while the user drags the window's edge
            if (uMsg = 0x5 && wParam != 1 && Ui.Sizers.Has(hWnd)) {
                Result := DllCall("comctl32\DefSubclassProc", "Ptr", hWnd, "UInt", uMsg, "Ptr", wParam, "Ptr", lParam, "Ptr")
                try Ui.Sizers[hWnd].Call(lParam & 0xFFFF, (lParam >> 16) & 0xFFFF)
                return Result
            }
            ; Mouse back button (it arrives as APPCOMMAND_BROWSER_BACKWARD, passed up from child windows)
            if (uMsg = 0x319 && ((lParam >> 16) & 0x0FFF) = 1 && IsObject(Ui.OnBack)) {
                try Ui.OnBack.Call()
                return 1
            }
            return DllCall("comctl32\DefSubclassProc", "Ptr", hWnd, "UInt", uMsg, "Ptr", wParam, "Ptr", lParam, "Ptr")
        }
    }

    ; Called for the mouse back button in any window set up with Ui.Init
    static OnBack := ""

    ; Solid brush per color, kept for the life of the app (for WM_CTLCOLOR* replies)
    static Brush(Hex) {
        static Brushes := Map()
        if !Brushes.Has(Hex)
            Brushes[Hex] := DllCall("CreateSolidBrush", "UInt", Ui.ColorRef(Hex), "Ptr")
        return Brushes[Hex]
    }

    ; Dark drop-down: themed box, plus a dark scrollbar in its list (colors come from WM_CTLCOLORLISTBOX).
    ; The list's frame, which Windows draws in a bright blue, is painted over in the field border color
    static DarkDDL(Ctrl) {
        static Proc := CallbackCreate(ListProc, , 6)
        Ui.Theme(Ctrl.Hwnd, "DarkMode_CFD")
        cbi := Buffer(A_PtrSize = 8 ? 64 : 52, 0)
        NumPut("UInt", cbi.Size, cbi, 0)
        if DllCall("GetComboBoxInfo", "Ptr", Ctrl.Hwnd, "Ptr", cbi) {
            hList := NumGet(cbi, A_PtrSize = 8 ? 56 : 48, "Ptr")
            Ui.Theme(hList, "DarkMode_Explorer")
            DllCall("comctl32\SetWindowSubclass", "Ptr", hList, "Ptr", Proc, "UPtr", 11, "Ptr", 0)
        }
        return Ctrl

        ListProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData) {
            r := DllCall("comctl32\DefSubclassProc", "Ptr", hWnd, "UInt", uMsg, "Ptr", wParam, "Ptr", lParam, "Ptr")
            if (uMsg = 0x85 || uMsg = 0x317) { ; WM_NCPAINT, WM_PRINT (the opening animation)
                hdc := uMsg = 0x317 ? wParam : DllCall("GetWindowDC", "Ptr", hWnd, "Ptr")
                rc := Buffer(16)
                DllCall("GetWindowRect", "Ptr", hWnd, "Ptr", rc)
                w := NumGet(rc, 8, "Int") - NumGet(rc, 0, "Int"), h := NumGet(rc, 12, "Int") - NumGet(rc, 4, "Int")
                NumPut("Int", 0, "Int", 0, "Int", w, "Int", h, rc)
                DllCall("FrameRect", "Ptr", hdc, "Ptr", rc, "Ptr", Ui.Brush(Ui.C.FieldBorder))
                if (uMsg = 0x85)
                    DllCall("ReleaseDC", "Ptr", hWnd, "Ptr", hdc)
            }
            return r
        }
    }

    ;## Painting

    ; Paints a static control entirely with Fn(hdc, w, h, hwnd), double buffered
    static Paint(Ctrl, Fn) {
        static Proc := CallbackCreate(PaintProc, , 6)
        Ui.Painters[Ctrl.Hwnd] := Fn
        DllCall("comctl32\SetWindowSubclass", "Ptr", Ctrl.Hwnd, "Ptr", Proc, "UPtr", 11, "Ptr", 0)
        return Ctrl

        PaintProc(hWnd, uMsg, wParam, lParam, uIdSubclass, dwRefData) {
            if (uMsg = 0x0F) { ; WM_PAINT
                Critical ; another paint starting midway (from an event thread) would leave this one half drawn
                ps := Buffer(A_PtrSize = 8 ? 72 : 64)
                hdc := DllCall("BeginPaint", "Ptr", hWnd, "Ptr", ps, "Ptr")
                rc := Buffer(16)
                DllCall("GetClientRect", "Ptr", hWnd, "Ptr", rc)
                w := NumGet(rc, 8, "Int"), h := NumGet(rc, 12, "Int")
                mdc := DllCall("CreateCompatibleDC", "Ptr", hdc, "Ptr")
                bmp := DllCall("CreateCompatibleBitmap", "Ptr", hdc, "Int", w, "Int", h, "Ptr")
                oBmp := DllCall("SelectObject", "Ptr", mdc, "Ptr", bmp, "Ptr")
                try Ui.Painters[hWnd].Call(mdc, w, h, hWnd)
                DllCall("BitBlt", "Ptr", hdc, "Int", 0, "Int", 0, "Int", w, "Int", h, "Ptr", mdc, "Int", 0, "Int", 0, "UInt", 0xCC0020)
                DllCall("SelectObject", "Ptr", mdc, "Ptr", oBmp)
                DllCall("DeleteObject", "Ptr", bmp), DllCall("DeleteDC", "Ptr", mdc)
                DllCall("EndPaint", "Ptr", hWnd, "Ptr", ps)
                return 0
            }
            if (uMsg = 0x14) ; WM_ERASEBKGND, painted in WM_PAINT
                return 1
            if (uMsg = 0x02) ; WM_DESTROY
                Ui.Painters.Delete(hWnd)
            return DllCall("comctl32\DefSubclassProc", "Ptr", hWnd, "UInt", uMsg, "Ptr", wParam, "Ptr", lParam, "Ptr")
        }
    }

    static Fill(hdc, L, T, R, B, Hex) {
        rc := Buffer(16)
        NumPut("Int", L, "Int", T, "Int", R, "Int", B, rc)
        hBrush := DllCall("CreateSolidBrush", "UInt", Ui.ColorRef(Hex), "Ptr")
        DllCall("FillRect", "Ptr", hdc, "Ptr", rc, "Ptr", hBrush)
        DllCall("DeleteObject", "Ptr", hBrush)
    }

    ; Rounded rectangle; Radius in pixels. Without BorderHex the border is the fill color
    static RoundBox(hdc, L, T, R, B, Radius, FillHex, BorderHex := "") {
        hBrush := DllCall("CreateSolidBrush", "UInt", Ui.ColorRef(FillHex), "Ptr")
        hPen := DllCall("CreatePen", "Int", 0, "Int", 1, "UInt", Ui.ColorRef(BorderHex = "" ? FillHex : BorderHex), "Ptr")
        oBrush := DllCall("SelectObject", "Ptr", hdc, "Ptr", hBrush, "Ptr")
        oPen := DllCall("SelectObject", "Ptr", hdc, "Ptr", hPen, "Ptr")
        DllCall("RoundRect", "Ptr", hdc, "Int", L, "Int", T, "Int", R, "Int", B, "Int", Radius * 2, "Int", Radius * 2)
        DllCall("SelectObject", "Ptr", hdc, "Ptr", oBrush), DllCall("SelectObject", "Ptr", hdc, "Ptr", oPen)
        DllCall("DeleteObject", "Ptr", hBrush), DllCall("DeleteObject", "Ptr", hPen)
    }

    ; Width of Str in 96-DPI units, in the UI font at Pt and Weight
    static TextWidth(Str, Pt, Weight := 400) {
        hdc := DllCall("GetDC", "Ptr", 0, "Ptr")
        oFont := DllCall("SelectObject", "Ptr", hdc, "Ptr", Ui.Font(Ui.FontName, Pt, Weight), "Ptr")
        Size := Buffer(8, 0)
        DllCall("GetTextExtentPoint32", "Ptr", hdc, "Str", Str, "Int", StrLen(Str), "Ptr", Size)
        DllCall("SelectObject", "Ptr", hdc, "Ptr", oFont), DllCall("ReleaseDC", "Ptr", 0, "Ptr", hdc)
        return Ui.Units(NumGet(Size, 0, "Int"))
    }

    ; Flags default: DT_VCENTER | DT_SINGLELINE | DT_END_ELLIPSIS | DT_NOPREFIX
    static Text(hdc, Str, L, T, R, B, Hex, hFont, Flags := 0x8824) {
        rc := Buffer(16)
        NumPut("Int", L, "Int", T, "Int", R, "Int", B, rc)
        DllCall("SetBkMode", "Ptr", hdc, "Int", 1)
        DllCall("SetTextColor", "Ptr", hdc, "UInt", Ui.ColorRef(Hex))
        oFont := DllCall("SelectObject", "Ptr", hdc, "Ptr", hFont, "Ptr")
        DllCall("DrawText", "Ptr", hdc, "Str", Str, "Int", -1, "Ptr", rc, "UInt", Flags)
        DllCall("SelectObject", "Ptr", hdc, "Ptr", oFont)
    }

    ; Icon glyph centered on its drawn shape rather than its character cell, whose side bearings
    ; differ from glyph to glyph (DrawText centering leaves some icons a pixel or two off)
    static Icon(hdc, Icon, L, T, R, B, Hex, Pt) {
        static Metrics := Map()
        hFont := Ui.Font(Icons.Font, Pt)
        DllCall("SetBkMode", "Ptr", hdc, "Int", 1)
        DllCall("SetTextColor", "Ptr", hdc, "UInt", Ui.ColorRef(Hex))
        oFont := DllCall("SelectObject", "Ptr", hdc, "Ptr", hFont, "Ptr")
        Key := Icon "|" hFont
        if !Metrics.Has(Key) {
            gm := Buffer(20, 0), mat := Buffer(16, 0)
            NumPut("UShort", 1, mat, 2), NumPut("UShort", 1, mat, 14) ; identity MAT2 (FIXED 1.0 at eM11 and eM22)
            if (DllCall("GetGlyphOutlineW", "Ptr", hdc, "UInt", Ord(Icon), "UInt", 0, "Ptr", gm, "UInt", 0, "Ptr", 0, "Ptr", mat, "UInt") = 0xFFFFFFFF)
                Metrics[Key] := ""
            else ; black box width and height, and its origin relative to the pen position on the baseline
                Metrics[Key] := [NumGet(gm, 0, "UInt"), NumGet(gm, 4, "UInt"), NumGet(gm, 8, "Int"), NumGet(gm, 12, "Int")]
        }
        m := Metrics[Key]
        if IsObject(m) {
            x := (L + R - m[1]) // 2 - m[3], y := (T + B - m[2]) // 2 + m[4]
            oAlign := DllCall("SetTextAlign", "Ptr", hdc, "UInt", 24, "UInt") ; TA_BASELINE
            DllCall("TextOutW", "Ptr", hdc, "Int", x, "Int", y, "Str", Icon, "Int", StrLen(Icon))
            DllCall("SetTextAlign", "Ptr", hdc, "UInt", oAlign)
        } else {
            rc := Buffer(16)
            NumPut("Int", L, "Int", T, "Int", R, "Int", B, rc)
            DllCall("DrawText", "Ptr", hdc, "Str", Icon, "Int", -1, "Ptr", rc, "UInt", 0x25)
        }
        DllCall("SelectObject", "Ptr", hdc, "Ptr", oFont)
    }

    static Dot(hdc, Cx, Cy, Radius, Hex) => Ui.RoundBox(hdc, Cx - Radius, Cy - Radius, Cx + Radius, Cy + Radius, Radius, Hex)

    ;## Controls

    ; Text label. Bg must match whatever is behind it (window or card color)
    static Label(G, Str, Hex := "", Bg := "", Pt := 10, Weight := 400, Opt := "") {
        G.SetFont("s" Ui.Pt(Pt) " w" Weight " c" (Hex = "" ? Ui.C.Text : Hex), Ui.FontName)
        Ctrl := G.Add("Text", "+0x200 Background" (Bg = "" ? Ui.C.Back : Bg) " " Opt, Str) ; SS_CENTERIMAGE: vertically centered
        G.SetFont("s" Ui.Pt(10) " w400 c" Ui.C.Text, Ui.FontName)
        return Ctrl
    }

    ; Single icon glyph as a label. Painted with GDI because the compiled exe loads the icon font from
    ; memory, which GDI can use by name but Gui.SetFont can't find
    static Glyph(G, Icon, Bg := "", Hex := "", Pt := 13) {
        Bg := Bg = "" ? Ui.C.Back : Bg, Hex := Hex = "" ? "CFCFCF" : Hex
        Ctrl := G.Add("Text")
        Ui.Paint(Ctrl, (hdc, w, h, *) => (Ui.Fill(hdc, 0, 0, w, h, Bg), Ui.Icon(hdc, Icon, 0, 0, w, h, Hex, Pt)))
        return Ctrl
    }

    ; Card panel behind a row of settings; created first and kept at the bottom of the z-order
    static Card(G, Bg := "") {
        Bg := Bg = "" ? Ui.C.Back : Bg
        Ctrl := G.Add("Text", "+0x4000000") ; WS_CLIPSIBLINGS so it never paints over the controls on it
        Ctrl.Layer := "card"
        Ui.Paint(Ctrl, (hdc, w, h, *) => (Ui.Fill(hdc, 0, 0, w, h, Bg), Ui.RoundBox(hdc, 0, 0, w, h, Ui.S(4), Ui.C.Card, Ui.C.CardBorder)))
        return Ctrl
    }

    ; Small rounded tag, such as "all profiles"
    static Badge(G, Str, Bg := "") {
        Bg := Bg = "" ? Ui.C.Back : Bg
        Ctrl := G.Add("Text")
        Ui.Paint(Ctrl, (hdc, w, h, *) => (Ui.Fill(hdc, 0, 0, w, h, Bg), Ui.RoundBox(hdc, 0, 0, w, h, Ui.S(3), Bg, "2F5F7A")
            , Ui.Text(hdc, Str, 0, 0, w, h, Ui.C.Accent, Ui.Font(Ui.FontName, 8), 0x25)))
        return Ctrl
    }

    static ToBottom(Ctrl) => DllCall("SetWindowPos", "Ptr", Ctrl.Hwnd, "Ptr", 1, "Int", 0, "Int", 0, "Int", 0, "Int", 0, "UInt", 0x13) ; HWND_BOTTOM

    ; Puts painted backgrounds under everything else: field frames above cards, cards at the bottom.
    ; Call once after all controls of a window are created
    static Stack(G) {
        Frames := [], Cards := []
        for Hwnd, Ctrl in G {
            if Ctrl.HasProp("Layer")
                (Ctrl.Layer = "card" ? Cards : Frames).Push(Ctrl)
        }
        for Ctrl in Frames
            Ui.ToBottom(Ctrl)
        for Ctrl in Cards
            Ui.ToBottom(Ctrl)
    }

    ; Square icon button with a tooltip. Quiet buttons have no fill until hovered
    static IconButton(G, Icon, Tip, OnClick, Quiet := false, Bg := "") {
        Ctrl := G.Add("Button")
        Ctrl.Spec := { Kind: "icon", Icon: Icon, Quiet: Quiet, Bg: Bg = "" ? Ui.C.Back : Bg }
        Ui._Owner(Ctrl)
        Ui.Tip(G, Ctrl, Tip)
        if IsObject(OnClick)
            Ctrl.OnEvent("Click", OnClick)
        return Ctrl
    }

    ; Sidebar entry: icon and text, with the selection pill when Ctrl.Spec.Selected is true
    static NavItem(G, Icon, Str, OnClick) {
        Ctrl := G.Add("Button", , Str)
        Ctrl.Spec := { Kind: "nav", Icon: Icon, Selected: false, Bg: Ui.C.Back }
        Ui._Owner(Ctrl)
        Ctrl.OnEvent("Click", OnClick)
        return Ctrl
    }

    ; On/off switch. OnChange(Ctrl) is called after the value flips; Ctrl.Value is 1 or 0
    static Toggle(G, Checked, OnChange, Bg := "") {
        Ctrl := G.Add("CheckBox", "Checked" (Checked ? 1 : 0))
        Ctrl.Spec := { Kind: "toggle", Bg: Bg = "" ? Ui.C.Card : Bg }
        Ui._Owner(Ctrl)
        Ctrl.OnEvent("Click", (c, *) => (c.Redraw(), OnChange(c)))
        return Ctrl
    }

    ; Text field: a painted frame with a borderless edit inside. Use Ui.MoveField to place it
    static Field(G, Value := "", OnChange := "", Bg := "") {
        Bg := Bg = "" ? Ui.C.Card : Bg
        Frame := G.Add("Text", "+0x4000000")
        Frame.Layer := "frame"
        Ui.Paint(Frame, (hdc, w, h, *) => (Ui.Fill(hdc, 0, 0, w, h, Bg)
            , Ui.RoundBox(hdc, 0, 0, w, h, Ui.S(4), Ui.C.Field, Ui.C.FieldBorder)
            , Ui.Fill(hdc, Ui.S(2), h - 1, w - Ui.S(2), h, Ui.C.FieldLine)))
        Ed := G.Add("Edit", "-E0x200 -Wrap r1 Background" Ui.C.Field, Value)
        Ui.Theme(Ed.Hwnd, "DarkMode_Explorer")
        Ed.Frame := Frame
        if IsObject(OnChange)
            Ed.OnEvent("Change", OnChange)
        return Ed
    }

    static MoveField(Ed, X, Y, W, H := 32) {
        Ui.Move(Ed.Frame, X, Y, W, H)
        Ui.Move(Ed, X + 9, Y + (H - 20) / 2, W - 18, 20)
        Ed.Frame.Redraw()
    }

    ; Color swatch; Ctrl.Color holds the RRGGBB value ("" draws an empty swatch)
    static Swatch(G, Hex, OnClick := "", Bg := "") {
        Bg := Bg = "" ? Ui.C.Card : Bg
        Ctrl := G.Add("Text", "+0x100") ; SS_NOTIFY for clicks
        Ctrl.Color := Hex
        Ui.Paint(Ctrl, (hdc, w, h, *) => (Ui.Fill(hdc, 0, 0, w, h, Bg)
            , Ctrl.Color = "" ? Ui.RoundBox(hdc, 0, 0, w, h, Ui.S(4), Ui.C.Field, Ui.C.FieldLine)
                              : Ui.RoundBox(hdc, 0, 0, w, h, Ui.S(4), Ctrl.Color, "555555")))
        if IsObject(OnClick)
            Ctrl.OnEvent("Click", OnClick)
        return Ctrl
    }

    ; Dark list with custom-drawn rows and no header (pages draw their own column labels).
    ; Cells(Row) returns one entry per column: a string, {Text, Color}, or a function
    ; (hdc, L, T, R, B) that draws the cell. Set column widths with Ui.SetColumns
    static List(G, Columns, Cells, RowH := 34) {
        G.SetFont("s" Ui.Pt(10) " c" Ui.C.Text, Ui.FontName)
        LV := G.Add("ListView", "-Hdr -E0x200 -Multi +LV0x10020 NoSortHdr Background" Ui.C.List, Columns)
        Ui.Theme(LV.Hwnd, "DarkMode_Explorer")
        IL := DllCall("comctl32\ImageList_Create", "Int", 1, "Int", Ui.S(RowH), "UInt", 0x20, "Int", 1, "Int", 1, "Ptr") ; sets the row height
        SendMessage(0x1003, 1, IL, LV) ; LVM_SETIMAGELIST, LVSIL_SMALL
        LV.ColPx := []
        Ui.Drawers[LV.Hwnd] := ObjBindMethod(Ui, "_DrawListRow", LV, Cells)
        return LV
    }

    ; Lets rows of a Ui.List be dragged to a new place. OnDrop(From, To) is called with the dragged row and
    ; the row it should end up at (both 1-based); the list itself isn't changed
    static DragRows(LV, OnDrop) {
        LV.DropAt := 0
        Ui.Draggers[LV.Hwnd] := { LV: LV, OnDrop: OnDrop }
    }

    ; Mouse y in the list's client area while the left button is held, "" once it's released.
    ; Replaceable, so tests can play a drag back
    static DragMouseY := Ui._DragMouseY

    static _DragMouseY(hLV) {
        if !GetKeyState("LButton", "P")
            return ""
        pt := Buffer(8)
        DllCall("GetCursorPos", "Ptr", pt)
        DllCall("ScreenToClient", "Ptr", hLV, "Ptr", pt)
        return NumGet(pt, 4, "Int")
    }

    ; Follows the mouse while a row is dragged, showing where it will go, and scrolls near the edges
    static _DragRows(hLV, From) {
        d := Ui.Draggers[hLV], LV := d.LV
        cr := Buffer(16)
        while ((y := Ui.DragMouseY(hLV)) != "") {
            DllCall("GetClientRect", "Ptr", hLV, "Ptr", cr)
            if (y < Ui.S(12))
                SendMessage(0x115, 0, 0, LV) ; WM_VSCROLL, SB_LINEUP
            else if (y > NumGet(cr, 12, "Int") - Ui.S(12))
                SendMessage(0x115, 1, 0, LV) ; SB_LINEDOWN
            At := Ui._DropIndex(hLV, y)
            if (At != LV.DropAt)
                LV.DropAt := At, DllCall("InvalidateRect", "Ptr", hLV, "Ptr", 0, "Int", 0)
            Sleep(15)
        }
        At := LV.DropAt, LV.DropAt := 0
        DllCall("InvalidateRect", "Ptr", hLV, "Ptr", 0, "Int", 0)
        To := At > From ? At - 1 : At ; the row's own slot closes up when it moves down
        if (At && To != From)
            d.OnDrop.Call(From, To)
    }

    ; Insertion point for a row dropped at client y: before the first row whose middle is below it
    static _DropIndex(hLV, y) {
        rc := Buffer(16)
        Count := DllCall("SendMessage", "Ptr", hLV, "UInt", 0x1004, "Ptr", 0, "Ptr", 0) ; LVM_GETITEMCOUNT
        Loop Count {
            NumPut("Int", 0, rc) ; LVIR_BOUNDS
            DllCall("SendMessage", "Ptr", hLV, "UInt", 0x100E, "Ptr", A_Index - 1, "Ptr", rc) ; LVM_GETITEMRECT
            if (y < (NumGet(rc, 4, "Int") + NumGet(rc, 12, "Int")) // 2)
                return A_Index
        }
        return Count + 1
    }

    ; Widths in 96-DPI units
    static SetColumns(LV, Widths) {
        LV.ColPx := []
        for i, w in Widths
            LV.ModifyCol(i, Ui.S(w)), LV.ColPx.Push(Ui.S(w))
    }

    static _DrawListRow(LV, Cells, hLV, lParam) {
        Stage := NumGet(lParam, 3 * A_PtrSize, "UInt")
        if (Stage = 0x1) ; CDDS_PREPAINT
            return 0x30 ; CDRF_NOTIFYITEMDRAW | CDRF_NOTIFYPOSTPAINT
        if (Stage = 0x2) ; CDDS_POSTPAINT: cover the column lines the theme draws below and beside the rows
            return Ui._FillListGaps(hLV, NumGet(lParam, 4 * A_PtrSize, "Ptr"))
        if (Stage != 0x10001) ; CDDS_ITEMPREPAINT
            return 0
        hdc := NumGet(lParam, 4 * A_PtrSize, "Ptr"), Item := NumGet(lParam, 5 * A_PtrSize + 16, "UPtr")
        Row := Cells.Call(Item + 1)
        if !IsObject(Row)
            return 0
        rc := Buffer(16, 0)
        DllCall("SendMessage", "Ptr", hLV, "UInt", 0x100E, "Ptr", Item, "Ptr", rc) ; LVM_GETITEMRECT, LVIR_BOUNDS
        L := NumGet(rc, 0, "Int"), T := NumGet(rc, 4, "Int"), R := NumGet(rc, 8, "Int"), B := NumGet(rc, 12, "Int")
        Sel := DllCall("SendMessage", "Ptr", hLV, "UInt", 0x102C, "Ptr", Item, "Ptr", 2) & 2 ; LVM_GETITEMSTATE, LVIS_SELECTED
        Ui.Fill(hdc, L, T, R, B, Sel ? Ui.C.ListSel : Ui.C.List)
        Ui.Fill(hdc, L, B - 1, R, B, Ui.C.ListLine)
        x := L, P := Ui.S(10), F := Ui.Font(Ui.FontName, 10)
        for i, w in LV.ColPx {
            Cell := Row.Length >= i ? Row[i] : ""
            if (Cell is Func)
                Cell(hdc, x + P, T, x + w - P, B)
            else if IsObject(Cell)
                Ui.Text(hdc, Cell.Text, x + P, T, x + w - P, B, Cell.Color, F)
            else
                Ui.Text(hdc, Cell, x + P, T, x + w - P, B, Ui.C.Text, F)
            x += w
        }
        if (LV.HasProp("DropAt") && LV.DropAt) { ; drop marker while a row is dragged
            if (LV.DropAt = Item + 1)
                Ui.Fill(hdc, L, T, R, T + Ui.S(2), Ui.C.Accent)
            else if (LV.DropAt = Item + 2 && Item + 1 = LV.GetCount())
                Ui.Fill(hdc, L, B - Ui.S(2), R, B, Ui.C.Accent)
        }
        return 4 ; CDRF_SKIPDEFAULT
    }

    static _FillListGaps(hLV, hdc) {
        cr := Buffer(16)
        DllCall("GetClientRect", "Ptr", hLV, "Ptr", cr)
        W := NumGet(cr, 8, "Int"), H := NumGet(cr, 12, "Int")
        Count := DllCall("SendMessage", "Ptr", hLV, "UInt", 0x1004, "Ptr", 0, "Ptr", 0) ; LVM_GETITEMCOUNT
        Bottom := 0, Right := 0
        if Count {
            rc := Buffer(16, 0)
            DllCall("SendMessage", "Ptr", hLV, "UInt", 0x100E, "Ptr", Count - 1, "Ptr", rc) ; last row
            Bottom := Max(0, NumGet(rc, 12, "Int")), Right := NumGet(rc, 8, "Int")
        }
        if (Bottom < H)
            Ui.Fill(hdc, 0, Bottom, W, H, Ui.C.List)
        if (Right < W)
            Ui.Fill(hdc, Right, 0, W, Min(Bottom, H), Ui.C.List)
        return 0
    }

    static _Owner(Ctrl) {
        Ui.Theme(Ctrl.Hwnd, "DarkMode_Explorer") ; keeps hot/pressed states reported
        Ui.Drawers[Ctrl.Hwnd] := ObjBindMethod(Ui, "_DrawOwned", Ctrl)
    }

    static _DrawOwned(Ctrl, hCtrl, lParam) {
        if (NumGet(lParam, 3 * A_PtrSize, "UInt") != 1) ; CDDS_PREPAINT
            return 0
        hdc := NumGet(lParam, 4 * A_PtrSize, "Ptr")
        L := NumGet(lParam, 5 * A_PtrSize, "Int"), T := NumGet(lParam, 5 * A_PtrSize + 4, "Int")
        R := NumGet(lParam, 5 * A_PtrSize + 8, "Int"), B := NumGet(lParam, 5 * A_PtrSize + 12, "Int")
        St := NumGet(lParam, 6 * A_PtrSize + 16, "UInt")
        Hot := St & 0x40, Pressed := St & 0x1, Disabled := St & 0x4, KeyFocus := (St & 0x10) && (St & 0x200)
        Sp := Ctrl.Spec, Rad := Ui.S(4)
        Ui.Fill(hdc, L, T, R, B, Sp.Bg)

        switch Sp.Kind {
            case "icon":
                if (!Sp.Quiet || Hot || Pressed)
                    Ui.RoundBox(hdc, L, T, R, B, Rad, Pressed ? Ui.C.Pressed : Hot ? Ui.C.Hot : Ui.C.Field, Sp.Quiet ? "" : Ui.C.FieldBorder)
                if KeyFocus
                    Ui.RoundBox(hdc, L, T, R, B, Rad, Pressed ? Ui.C.Pressed : Hot ? Ui.C.Hot : Ui.C.Field, Ui.C.Accent)
                Ui.Icon(hdc, Sp.Icon, L, T, R, B, Disabled ? Ui.C.Disabled : "E8E8E8", 12)
            case "text": ; dialog button; the primary one is filled with the accent color
                Fill := Sp.Primary ? (Pressed ? "3AA0D8" : Hot ? "6FD0FF" : Ui.C.Accent) : (Pressed ? Ui.C.Pressed : Hot ? Ui.C.Hot : Ui.C.Field)
                Ui.RoundBox(hdc, L, T, R, B, Rad, Fill, KeyFocus ? (Sp.Primary ? "FFFFFF" : Ui.C.Accent) : Sp.Primary ? "" : Ui.C.FieldBorder)
                Ui.Text(hdc, Ctrl.Text, L, T, R, B, Sp.Primary ? "000000" : Disabled ? Ui.C.Disabled : Ui.C.Text, Ui.Font(Ui.FontName, 10), 0x25)
            case "nav":
                if (Sp.Selected || Hot)
                    Ui.RoundBox(hdc, L, T, R, B, Rad, Sp.Selected ? Ui.C.NavSel : Ui.C.NavHot)
                if (Sp.Selected)
                    Ui.RoundBox(hdc, L, T + (B - T) // 2 - Ui.S(8), L + Ui.S(3), T + (B - T) // 2 + Ui.S(8), Ui.S(2), Ui.C.Accent)
                Ui.Icon(hdc, Sp.Icon, L + Ui.S(12), T, L + Ui.S(36), B, "CFCFCF", 13)
                Ui.Text(hdc, Ctrl.Text, L + Ui.S(46), T, R - Ui.S(8), B, Ui.C.Text, Ui.Font(Ui.FontName, 10))
                if KeyFocus
                    Ui.RoundBox(hdc, L, T, L + 1, B, 0, Ui.C.Accent)
            case "toggle":
                On := SendMessage(0xF0, 0, 0, Ctrl) = 1 ; BM_GETCHECK
                W := Ui.S(40), H := Ui.S(20), X := L, Y := T + (B - T - H) // 2, K := Ui.S(12)
                if Disabled
                    Ui.RoundBox(hdc, X, Y, X + W, Y + H, H // 2, Sp.Bg, Ui.C.Disabled)
                else if On
                    Ui.RoundBox(hdc, X, Y, X + W, Y + H, H // 2, Ui.C.Accent)
                else
                    Ui.RoundBox(hdc, X, Y, X + W, Y + H, H // 2, Sp.Bg, Ui.C.Text2)
                Kx := On ? X + W - Ui.S(4) - K : X + Ui.S(4)
                Ui.Dot(hdc, Kx + K // 2, Y + H // 2, (Hot ? K + Ui.S(2) : K) // 2, Disabled ? Ui.C.Disabled : On ? "000000" : "D0D0D0")
                if KeyFocus
                    Ui.RoundBox(hdc, X - 2, Y - 2, X + W + 2, Y + 1 - 2, 0, Ui.C.Accent)
        }
        return 4 ; CDRF_SKIPDEFAULT
    }

    ; Tooltip for a control, shared tooltip window per GUI
    static Tip(G, Ctrl, Str) {
        if !Ui.Tips.Has(G.Hwnd) {
            tt := DllCall("CreateWindowEx", "UInt", 0x8, "Str", "tooltips_class32", "Ptr", 0, "UInt", 0x80000003
                , "Int", 0x80000000, "Int", 0x80000000, "Int", 0x80000000, "Int", 0x80000000, "Ptr", G.Hwnd, "Ptr", 0, "Ptr", 0, "Ptr", 0, "Ptr")
            Ui.Theme(tt, "DarkMode_Explorer")
            Ui.Tips[G.Hwnd] := tt
        }
        Size := A_PtrSize = 8 ? 72 : 48
        ti := Buffer(Size, 0)
        Txt := Buffer(StrPut(Str) * 2)
        StrPut(Str, Txt)
        Ui.TipTexts.Push(Txt)
        NumPut("UInt", Size, ti, 0), NumPut("UInt", 0x11, ti, 4) ; TTF_IDISHWND | TTF_SUBCLASS
        NumPut("Ptr", G.Hwnd, ti, 8), NumPut("Ptr", Ctrl.Hwnd, ti, 8 + A_PtrSize)
        NumPut("Ptr", Txt.Ptr, ti, A_PtrSize = 8 ? 48 : 36)
        DllCall("SendMessage", "Ptr", Ui.Tips[G.Hwnd], "UInt", 0x432, "Ptr", 0, "Ptr", ti) ; TTM_ADDTOOLW
    }

    ;## Dialogs

    ; Height in layout units of Str wrapped to W units, in the UI font at Pt
    static TextHeight(Str, Pt, W) {
        hdc := DllCall("GetDC", "Ptr", 0, "Ptr")
        oFont := DllCall("SelectObject", "Ptr", hdc, "Ptr", Ui.Font(Ui.FontName, Pt), "Ptr")
        rc := Buffer(16, 0)
        NumPut("Int", Ui.S(W), rc, 8)
        DllCall("DrawText", "Ptr", hdc, "Str", Str, "Int", -1, "Ptr", rc, "UInt", 0x410) ; DT_CALCRECT | DT_WORDBREAK
        DllCall("SelectObject", "Ptr", hdc, "Ptr", oFont), DllCall("ReleaseDC", "Ptr", 0, "Ptr", hdc)
        return Ui.Units(NumGet(rc, 12, "Int")) + 4
    }

    ; Dark replacement for MsgBox. Options may contain OKCancel or YesNo, an icon (Icon! Iconx Iconi Icon?)
    ; and DefaultN. Returns the button pressed ("OK", "Cancel", "Yes", "No"); closing it counts as the last button
    static MsgBox(Text, Title := "", Options := "", Owner := "") {
        Buttons := InStr(Options, "YesNo") ? ["Yes", "No"] : InStr(Options, "OKCancel") ? ["OK", "Cancel"] : ["OK"]
        Icon := InStr(Options, "Icon!") ? [Icons.alert_triangle, Ui.C.Warn] : InStr(Options, "Iconx") ? [Icons.alert_triangle, "FF99A4"]
              : InStr(Options, "Iconi") ? [Icons.info_circle, Ui.C.Accent] : InStr(Options, "Icon?") ? [Icons.help_circle, Ui.C.Accent] : ""
        Def := RegExMatch(Options, "Default(\d)", &m) ? Min(Integer(m[1]), Buttons.Length) : 1
        return Ui._Dialog(Title = "" ? APP_NAME : Title, Text, Icon, Buttons, Def, false, "", Owner).Result
    }

    ; Dark replacement for InputBox. Returns {Result: "OK" or "Cancel", Value}
    static InputBox(Prompt, Title := "", Default := "", Owner := "") => Ui._Dialog(Title = "" ? APP_NAME : Title, Prompt, "", ["OK", "Cancel"], 1, true, Default, Owner)

    ; Modal dialog: owned by Owner (default: the active window, if it's one of this app's), which is
    ; disabled while the dialog is open. Waits for it to close, like MsgBox
    static _Dialog(Title, Text, Icon, Buttons, Def, WithField, Value, Owner) {
        if (Owner = "")
            Owner := (h := WinExist("A")) && WinGetPID("ahk_id " h) = ProcessExist() ? h : 0
        D := Gui("-MinimizeBox -MaximizeBox -DPIScale" (Owner ? " +Owner" Owner : " +AlwaysOnTop"), Title)
        Ui.Init(D)
        W := 460, X := 24, Y := 24, Tx := X
        if IsObject(Icon) {
            Ui.Move(Ui.Glyph(D, Icon[1], Ui.C.Back, Icon[2], 18), X - 2, Y - 4, 32, 32)
            Tx := X + 42
        }
        Tw := W - Tx - 24, Th := Max(24, Ui.TextHeight(Text, 10, Tw))
        Ui.Move(D.Add("Text", "Background" Ui.C.Back, Text), Tx, Y, Tw, Th)
        y := Y + Th + 18
        Res := { Result: "", Value: "" }, Ed := ""
        if WithField {
            Ed := Ui.Field(D, Value, , Ui.C.Back)
            Ui.MoveField(Ed, Tx, y, Tw, 32), y += 50
        }
        Bw := 100, Bx := W - 24 - Bw * Buttons.Length - 8 * (Buttons.Length - 1), Btns := []
        for i, Name in Buttons {
            b := D.Add("Button", i = Def ? "Default" : "", Name)
            b.Spec := { Kind: "text", Primary: i = Def, Bg: Ui.C.Back }
            Ui._Owner(b)
            b.OnEvent("Click", Done.Bind(Name))
            Ui.Move(b, Bx, y, Bw, 32), Bx += Bw + 8
            Btns.Push(b)
        }
        y += 32 + 22
        Cancel := Buttons[Buttons.Length]
        D.OnEvent("Close", (*) => (Done(Cancel), true))
        D.OnEvent("Escape", (*) => Done(Cancel))
        Ui.Stack(D)
        Pos := ""
        if Owner {
            WinGetPos(&ox, &oy, &ow, &oh, "ahk_id " Owner)
            Pos := " x" (ox + (ow - Ui.S(W)) // 2) " y" (oy + (oh - Ui.S(y)) // 2)
            WinSetEnabled(false, "ahk_id " Owner)
        }
        D.Show(Pos " w" Ui.S(W) " h" Ui.S(y))
        (WithField ? Ed : Btns[Def]).Focus()
        WinWaitClose("ahk_id " D.Hwnd)
        return Res

        Done(Name, *) {
            if (Res.Result != "")
                return
            Res.Result := Name
            if WithField
                Res.Value := Ed.Value
            if Owner {
                WinSetEnabled(true, "ahk_id " Owner)
                WinActivate("ahk_id " Owner)
            }
            for c in Btns
                Ui.Drawers.Delete(c.Hwnd)
            D.Destroy()
        }
    }

    ; Dark color picker. Returns RRGGBB, or "" when cancelled
    static PickColor(Owner, Hex) => Pickers.Color(Owner, Hex)

    ; Waits for the next key (with modifiers) or XButton1/XButton2/MButton and calls OnDone(hotkey).
    ; Escape cancels with OnDone(""); nothing pressed within 6 seconds also cancels
    static RecordHotkey(OnDone) {
        static Mouse := ["XButton1", "XButton2", "MButton"]
        ih := InputHook("L0 T6")
        ih.KeyOpt("{All}", "E")
        ih.KeyOpt("{LCtrl}{RCtrl}{LShift}{RShift}{LAlt}{RAlt}{LWin}{RWin}", "-E")
        Finished := false
        for b in Mouse
            Hotkey("*" b, MouseHit, "On")
        ih.OnEnd := (h) => Finish(h.EndReason = "EndKey" && h.EndKey != "Escape" ? Mods() h.EndKey : "")
        ih.Start()

        MouseHit(ThisHotkey) {
            Finish(Mods() SubStr(ThisHotkey, 2))
            ih.Stop()
        }
        Mods() => (GetKeyState("Ctrl") ? "^" : "") (GetKeyState("Alt") ? "!" : "") (GetKeyState("Shift") ? "+" : "") (GetKeyState("LWin") || GetKeyState("RWin") ? "#" : "")
        Finish(Key) {
            if Finished
                return
            Finished := true
            for b in Mouse
                try Hotkey("*" b, "Off")
            OnDone(Key)
        }
    }
}
