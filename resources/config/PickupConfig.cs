using Godot;

namespace WTField;

public enum PickupKind { Speed, Rapid, Spiral }
public enum FormMode { Normal, Armed }
public enum ShotMode { Normal, Spiral }

[GlobalClass]
public partial class PickupConfig : Resource
{
	[ExportGroup("基础信息")]
	[Export] public PickupKind PickupType { get; set; }
	[Export] public string DisplayName { get; set; } = "移速道具";
	[Export(PropertyHint.Range, "0,1000,0.1,or_greater")] public double DropWeight { get; set; } = 1;
	[ExportGroup("显示资源")]
	[Export] public Texture2D IconTexture { get; set; }
	[ExportGroup("Buff 效果")]
	[Export(PropertyHint.Range, "0,120,0.1,or_greater")] public double Duration { get; set; } = 5;
	[Export(PropertyHint.Range, "0.1,5,0.05,or_greater")] public double MoveSpeedMultiplier { get; set; } = 1;
	[Export(PropertyHint.Range, "0.1,5,0.05,or_greater")] public double FireRateMultiplier { get; set; } = 1;
	[ExportGroup("形态与弹幕")]
	[Export] public FormMode PlayerFormMode { get; set; }
	[Export] public ShotMode ShotPattern { get; set; }
}
