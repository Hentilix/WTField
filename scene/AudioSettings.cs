using Godot;

namespace WTField;

public partial class AudioSettings : Control
{
	[Signal] public delegate void OpenedEventHandler();
	[Signal] public delegate void ClosedEventHandler();

	public HSlider MusicSlider { get; private set; }
	public HSlider SfxSlider { get; private set; }
	public Button CloseButton { get; private set; }
	private AudioManager _audio;
	private Button _soundButton;
	private ColorRect _modal;
	private Label _musicValue;
	private Label _sfxValue;
	private Label _statusLabel;
	private Timer _previewTimer;
	private Control _previousFocus;
	private bool _draggingSfx;

	public override void _Ready()
	{
		_audio = GetNode<AudioManager>("/root/AudioManager");
		_soundButton = GetNode<Button>("SoundButton");
		_modal = GetNode<ColorRect>("Modal");
		var content = _modal.GetNode("Center/Panel/Content");
		MusicSlider = content.GetNode<HSlider>("MusicSlider");
		SfxSlider = content.GetNode<HSlider>("SFXSlider");
		_musicValue = content.GetNode<Label>("MusicHeading/Value");
		_sfxValue = content.GetNode<Label>("SFXHeading/Value");
		CloseButton = content.GetNode<Button>("Close");
		_statusLabel = content.GetNode<Label>("SaveStatus");
		_previewTimer = GetNode<Timer>("PreviewTimer");
		_soundButton.Pressed += OpenSettings;
		CloseButton.Pressed += CloseSettings;
		MusicSlider.ValueChanged += OnMusicChanged;
		SfxSlider.ValueChanged += OnSfxChanged;
		SfxSlider.DragStarted += OnSfxDragStarted;
		SfxSlider.DragEnded += OnSfxDragEnded;
		_previewTimer.Timeout += _audio.PreviewSfx;
		_audio.VolumeChanged += SyncControls;
		_audio.SettingsSaveStateChanged += OnSaveStateChanged;
		SyncControls();
		OnSaveStateChanged(_audio.SettingsSaveFailed);
	}

	public override void _Input(InputEvent @event) => HandleToggle(@event);
	public override void _UnhandledInput(InputEvent @event) => HandleToggle(@event);

	private void HandleToggle(InputEvent @event)
	{
		if (!@event.IsActionPressed("toggle_audio_settings"))
			return;
		if (IsOpen())
			CloseSettings();
		else
			OpenSettings();
		GetViewport().SetInputAsHandled();
	}

	public bool IsOpen() => _modal.Visible;

	public void OpenSettings()
	{
		if (IsOpen())
			return;
		_previousFocus = GetViewport().GuiGetFocusOwner();
		_soundButton.Disabled = true;
		_modal.Show();
		EmitSignal(SignalName.Opened);
		MusicSlider.GrabFocus();
	}

	public void CloseSettings()
	{
		if (!IsOpen())
			return;
		_previewTimer.Stop();
		_draggingSfx = false;
		_audio.FlushSettings();
		_modal.Hide();
		_soundButton.Disabled = false;
		if (IsInstanceValid(_previousFocus) && _previousFocus.IsVisibleInTree())
			_previousFocus.GrabFocus();
		else
			_soundButton.GrabFocus();
		EmitSignal(SignalName.Closed);
	}

	private void SyncControls()
	{
		MusicSlider.SetValueNoSignal(Mathf.Round(_audio.MusicVolume * 100f));
		SfxSlider.SetValueNoSignal(Mathf.Round(_audio.SfxVolume * 100f));
		_musicValue.Text = $"{(int)MusicSlider.Value}%";
		_sfxValue.Text = $"{(int)SfxSlider.Value}%";
	}

	private void OnMusicChanged(double value) => _audio.SetMusicVolume((float)(value / 100.0));

	private void OnSfxChanged(double value)
	{
		_audio.SetSfxVolume((float)(value / 100.0));
		if (!_draggingSfx)
			_previewTimer.Start();
	}

	private void OnSfxDragStarted()
	{
		_draggingSfx = true;
		_previewTimer.Stop();
	}

	private void OnSfxDragEnded(bool changed)
	{
		_draggingSfx = false;
		if (changed)
			_audio.PreviewSfx();
	}

	private void OnSaveStateChanged(bool failed) => _statusLabel.Visible = failed;

	public override void _ExitTree()
	{
		_audio.VolumeChanged -= SyncControls;
		_audio.SettingsSaveStateChanged -= OnSaveStateChanged;
		_audio.FlushSettings();
	}
}
