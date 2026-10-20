; Thumbnails: how this profile's thumbnails look, with a preview at the top
class ThumbnailsPage extends SettingsPage {
    static PosKeys := ["TopLeft", "TopRight", "BottomLeft", "BottomRight", "Center"]
    static PosNames := ["Top left", "Top right", "Bottom left", "Bottom right", "Centered"]

    Build() {
        G := this.G, this.ProfileScoped := true
        this.AddHeader()
        this.Notice := Ui.Label(G, "The Default profile is a template and can't be changed. Create or copy a profile to edit thumbnails.", Ui.C.Text2, , 10)

        this.PreviewCard := Ui.Card(G)
        this.Preview := G.Add("Text")
        Ui.Paint(this.Preview, ObjBindMethod(this, "PaintPreview"))
        this.PreviewNote := Ui.Label(G, "Preview of a thumbnail with these settings. Per-character colors from Characters override them.", Ui.C.Text2, Ui.C.Card, 9, , "+0x4000")

        r := this.RName := SettingsRow(this, Icons.typography, "Show character name")
        this.BindToggle(r, "ShowThumbnailTextOverlay")
        r := this.RFont := SettingsRow(this, "", "Font, size and color")
        this.BindColor(r, "ThumbnailTextColor")
        this.BindNumber(r, "ThumbnailTextSize", 56, true, 1)
        this.FontBtn := r.Add(Ui.IconButton(G, Icons.letter_case, "Choose a font", (*) => this.ChooseFont(), false, Ui.C.Card), 32, 32)
        this.Bound.Push(this.FontBtn)
        this.FontField := this.BindText(r, "ThumbnailTextFont", 170)
        r := this.RPos := SettingsRow(this, "", "Name position")
        this.PosDDL := r.Add(Ui.DarkDDL(G.Add("DDL", "Background" Ui.C.Field, ThumbnailsPage.PosNames)), 200, 30)
        this.PosDDL.OnEvent("Change", (c, *) => this.Set("ThumbnailTextPosition", ThumbnailsPage.PosKeys[c.Value]))
        this.Loaders.Push(() => this.Put(this.PosDDL, IndexOf(ThumbnailsPage.PosKeys, this.App.ThumbnailTextPosition)))
        this.Bound.Push(this.PosDDL)
        IndexOf(Arr, v) {
            for i, x in Arr
                if (x = v)
                    return i
            return 1
        }
        r := this.RMargins := SettingsRow(this, "", "Margins")
        this.BindNumber(r, ["ThumbnailTextMargins", "y"], 56)
        this.RowCaption(r, "Top", 34)
        this.BindNumber(r, ["ThumbnailTextMargins", "x"], 56)
        this.RowCaption(r, "Left", 34)

        r := this.RHighlight := SettingsRow(this, Icons.focus_2, "Highlight the active client", "Colored frame around the thumbnail of the client in front")
        this.BindToggle(r, "ShowClientHighlightBorder", false)
        this.RowCaption(r, "px", 22)
        this.BindNumber(r, "ClientHighligtBorderthickness", 56, true, 1)
        this.BindColor(r, "ClientHighligtColor")

        r := this.RInactive := SettingsRow(this, Icons.border_outer, "Borders on inactive clients", "A border around every other thumbnail")
        this.BindToggle(r, "ShowAllColoredBorders", true, (On) => this.InactiveEnabled(On))
        this.RowCaption(r, "px", 22)
        this.InactivePx := this.BindNumber(r, "InactiveClientBorderthickness", 56, true, 1)
        this.InactiveHex := this.BindColor(r, "InactiveClientBorderColor")

        r := this.ROpacity := SettingsRow(this, Icons.contrast, "Opacity", "How solid the thumbnails are, from 0 to 100 percent")
        this.RowCaption(r, "%", 22)
        f := r.Add(Ui.Field(G, "", (e, *) => IsInteger(v := Trim(e.Value)) && v >= 0 && v <= 100 ? this.Set("ThumbnailOpacity", v + 0) : 0), 64, 32)
        this.Loaders.Push(() => this.Put(f, this.App._JSON["_Profiles"][this.App.LastUsedProfile]["Thumbnail Settings"]["ThumbnailOpacity"]))
        this.Bound.Push(f)

        r := this.ROnTop := SettingsRow(this, Icons.stack_front, "Always on top", "Keep thumbnails above all other windows")
        this.BindToggle(r, "ShowThumbnailsAlwaysOnTop")
        r := this.RHide := SettingsRow(this, Icons.eye_off, "Hide when EVE isn't focused", "Hide the thumbnails while no EVE client is in front")
        this.BindToggle(r, "HideThumbnailsOnLostFocus", false)
    }

    ChooseFont() {
        Name := Pickers.Font(this.G.Hwnd, this.FontField.Value)
        if (Name = "")
            return
        this.Put(this.FontField, Name)
        this.Set("ThumbnailTextFont", Name)
    }

    Refresh() {
        super.Refresh()
        this.InactiveEnabled(this.App.ShowAllColoredBorders)
        this.Notice.Visible := this.IsDefaultProfile
    }

    ; Inactive border color and thickness only apply while borders on inactive clients are on
    InactiveEnabled(On) {
        On := On && !this.IsDefaultProfile
        for c in [this.InactivePx, this.InactiveHex, this.RInactive.Right[5].Ctrl] ; Right[5] is the color swatch
            c.Enabled := On
    }

    AfterSet() {
        this.Preview.Redraw()
    }

    Layout(X, Y, W, H) {
        y := this.LayoutHeader(X, Y, W)
        if this.IsDefaultProfile
            Ui.Move(this.Notice, X, y - 10, W, 24), y += 22
        Ui.Move(this.PreviewCard, X, y, W, 170)
        Ui.Move(this.Preview, X + 24, y + 18, 270, 134)
        Ui.Move(this.PreviewNote, X + 316, y + 18, W - 340, 134)
        y += 182
        y := this.RName.Layout(X, y, W) + 4
        y := this.RFont.Layout(X, y, W) + 4
        y := this.RPos.Layout(X, y, W) + 4
        y := this.RMargins.Layout(X, y, W) + 12
        y := this.RHighlight.Layout(X, y, W) + 4
        y := this.RInactive.Layout(X, y, W) + 12
        y := this.ROpacity.Layout(X, y, W) + 4
        y := this.ROnTop.Layout(X, y, W) + 4
        y := this.RHide.Layout(X, y, W)
        for c in [this.PreviewCard, this.Preview, this.PreviewNote]
            c.Redraw()
        return y
    }

    ; Draws a thumbnail as it would look with the current settings, at its real size
    PaintPreview(hdc, w, h, *) {
        App := this.App
        Ui.Fill(hdc, 0, 0, w, h, Ui.C.Card)
        try Bg := App.ThumbnailBackgroundColor
        catch
            Bg := "57504e"
        Ui.Fill(hdc, 0, 0, w, h, Valid(Bg) ? Bg : "57504e")
        Ui.Text(hdc, "EVE client view", 0, 0, w, h, "8A8580", Ui.Font(Ui.FontName, 9), 0x25)
        if App.ShowClientHighlightBorder {
            t := IsInteger(App.ClientHighligtBorderthickness) ? Ui.S(App.ClientHighligtBorderthickness) : Ui.S(4)
            c := Valid(App.ClientHighligtColor) ? App.ClientHighligtColor : "e36a0d"
            Ui.Fill(hdc, 0, 0, w, t, c), Ui.Fill(hdc, 0, h - t, w, h, c), Ui.Fill(hdc, 0, 0, t, h, c), Ui.Fill(hdc, w - t, 0, w, h, c)
        }
        if App.ShowThumbnailTextOverlay {
            Size := IsInteger(App.ThumbnailTextSize) ? App.ThumbnailTextSize : 12
            Mx := IsInteger(App.ThumbnailTextMargins["x"]) ? App.ThumbnailTextMargins["x"] : 15
            My := IsInteger(App.ThumbnailTextMargins["y"]) ? App.ThumbnailTextMargins["y"] : 5
            Col := Valid(App.ThumbnailTextColor) ? App.ThumbnailTextColor : "fac57a"
            Pos := App.ThumbnailTextPosition, Flags := 0x8820 ; single line, no prefix, ellipsis
            Flags |= InStr(Pos, "Right") ? 0x2 : Pos = "Center" ? 0x1 : 0 ; DT_RIGHT, DT_CENTER
            Flags |= InStr(Pos, "Bottom") ? 0x8 : Pos = "Center" ? 0x4 : 0 ; DT_BOTTOM, DT_VCENTER
            Inset := Pos = "Center" ? [0, 0] : [Ui.S(Mx), Ui.S(My)]
            Ui.Text(hdc, "Character name", Inset[1], Inset[2], w - Inset[1], h - Inset[2], Col, Ui.Font(App.ThumbnailTextFont, Size, 500), Flags)
        }
        Valid(Hex) => RegExMatch(Hex, "^[0-9A-Fa-f]{6}$")
    }
}
