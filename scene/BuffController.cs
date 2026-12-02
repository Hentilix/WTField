using System;
using Godot;

namespace WTField;

[GlobalClass]
public partial class BuffController : Node
{
	[Signal] public delegate void EffectsChangedEventHandler();

	public double MoveSpeedMultiplier { get; private set; } = 1;
	public double RapidFireRateMultiplier { get; private set; } = 1;
	public double FormFireRateMultiplier { get; private set; } = 1;
	public FormMode PlayerFormMode { get; private set; }
	public ShotMode ShotPattern { get; private set; }

	// Each player owns the active timers and a snapshot of each effect.
	private sealed class ActiveBuff
	{
		public double Remaining;
		public double Movement;
		public double FireRate;
		public FormMode Form;
		public ShotMode Pattern;
	}

	private readonly ActiveBuff[] active = new ActiveBuff[Enum.GetValues<PickupKind>().Length];

	public bool ApplyPickup(PickupConfig config)
	{
		if (config == null || !Enum.IsDefined(config.PickupType) ||
			!Enum.IsDefined(config.PlayerFormMode) || !Enum.IsDefined(config.ShotPattern) ||
			!PositiveFinite(config.Duration) || !PositiveFinite(config.MoveSpeedMultiplier) ||
			!PositiveFinite(config.FireRateMultiplier))
			return false;

		active[(int)config.PickupType] = new ActiveBuff
		{
			Remaining = config.Duration,
			Movement = config.MoveSpeedMultiplier,
			FireRate = config.FireRateMultiplier,
			Form = config.PlayerFormMode,
			Pattern = config.ShotPattern
		};
		RecalculateEffects();
		return true;
	}

	private static bool PositiveFinite(double value) => double.IsFinite(value) && value > 0;

	public void Tick(double delta)
	{
		if (!PositiveFinite(delta))
			return;
		bool expired = false;
		for (int i = 0; i < active.Length; i++)
		{
			var buff = active[i];
			if (buff == null)
				continue;
			buff.Remaining -= delta;
			if (buff.Remaining <= 0)
			{
				active[i] = null;
				expired = true;
			}
		}
		if (expired)
			RecalculateEffects();
	}

	public void ClearBuffs()
	{
		Array.Clear(active);
		RecalculateEffects();
	}

	public double GetRemainingTime(PickupKind type) =>
		Enum.IsDefined(type) ? active[(int)type]?.Remaining ?? 0 : 0;

	private void RecalculateEffects()
	{
		MoveSpeedMultiplier = active[(int)PickupKind.Speed]?.Movement ?? 1;
		RapidFireRateMultiplier = active[(int)PickupKind.Rapid]?.FireRate ?? 1;
		var spiral = active[(int)PickupKind.Spiral];
		FormFireRateMultiplier = spiral?.FireRate ?? 1;
		PlayerFormMode = spiral?.Form ?? FormMode.Normal;
		ShotPattern = spiral?.Pattern ?? ShotMode.Normal;
		EmitSignal(SignalName.EffectsChanged);
	}
}
