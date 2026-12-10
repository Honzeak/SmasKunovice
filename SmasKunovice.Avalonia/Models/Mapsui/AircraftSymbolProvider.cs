using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Avalonia.Media.Imaging;
using Mapsui.Styles;
using SmasKunovice.Avalonia.Models.Config;
using SmasKunovice.Avalonia.Models.Dronetag;
using MapsuiColor = Mapsui.Styles.Color;
using SystemColor = System.Drawing.Color;

namespace SmasKunovice.Avalonia.Models.Mapsui;

public class TargetStyleBuilder
{
    private static string SvgSymbolPath = $"file://{AssetProvider.GetFullAssetPath("Svg\\hexagon-full.svg")}";

    private static readonly MapsuiColor SelectedColor = MapsuiColor.Yellow;
    private static readonly MapsuiColor StaleColor = MapsuiColor.WhiteSmoke;
    private static readonly MapsuiColor DefaultColor = MapsuiColor.Green;
    private static readonly MapsuiColor DefaultDroneColor = MapsuiColor.Blue;

    private IStyle? _style;
    private ScoutData? _scoutData;
    private readonly Brush _defaultBrush = new(DefaultColor);
    private readonly Brush _selectedBrush = new(SelectedColor);
    private readonly Brush _staleBrush = new(StaleColor);
    
    [MemberNotNull(nameof(_style))]
    private void CheckInit()
    {
        if(_style is null) throw new InvalidOperationException($"{nameof(Initialize)} must be called before using the builder.");
    }

    public TargetStyleBuilder Initialize(ScoutData scoutData)
    {
        _scoutData = scoutData;

        if (_scoutData!.IsDrone())
        {
            _style = new ImageStyle
            {
                Image = new Image
                {
                    Source = SvgSymbolPath,
                    SvgFillColor = DefaultDroneColor
                },
                SymbolScale = 0.015f
            };
        }
        else if (_scoutData.IsVehicle())
            _style = new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = 0.25f,
                Fill = _defaultBrush
            };
        else
            _style = new SymbolStyle
            {
                SymbolType = SymbolType.Rectangle,
                SymbolScale = 0.25f,
                Fill = _defaultBrush
            };

        return this;
    }

    public IStyle Build()
    {
        CheckInit();
        var returnStyle = _style;
        _scoutData = null;
        _style = null;
        return returnStyle;
    }


    public TargetStyleBuilder WithSelected()
    {
        CheckInit();
        switch (_style)
        {
            case SymbolStyle symbolStyle:
                symbolStyle.SymbolScale = 0.4f;
                symbolStyle.Fill = _selectedBrush;
                break;
            case ImageStyle imageStyle:
                imageStyle.SymbolScale = 0.025f;
                imageStyle.Image.SvgFillColor = SelectedColor;
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
        
        return this;
    }

    public TargetStyleBuilder WithStale()
    {
        CheckInit();
        switch (_style)
        {
            case SymbolStyle symbolStyle:
                symbolStyle.Fill = _staleBrush;
                break;
            case ImageStyle imageStyle:
                imageStyle.Image.SvgFillColor = StaleColor;
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }

        return this;
    }
}