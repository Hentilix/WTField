using Godot;

namespace WTField;

public partial class Game : Node2D
{
	public const double SurvivalDuration = 60.0;
	public double RemainingTime { get; set; } = SurvivalDuration;
	public bool IsRoundOver { get; private set; }

	private bool _pausedBeforeAudioSettings;
	private AudioManager _audio;
	private Player _player;
	private Label _healthLabel;
	private TextureProgressBar _countdown;
	private ColorRect _gameOver;
	private Label _resultTitle;
	private Button _restartButton;
	private AudioSettings _audioSettings;

	public override void _Ready()
	{
		_audio = GetNode<AudioManager>("/root/AudioManager");
		_player = GetNode<Player>("Player");
		_healthLabel = GetNode<Label>("HUD/Health/Count");
		_countdown = GetNode<TextureProgressBar>("HUD/Countdown");
		_gameOver = GetNode<ColorRect>("HUD/GameOver");
		_resultTitle = _gameOver.GetNode<Label>("Center/Panel/Content/Title");
		_restartButton = _gameOver.GetNode<Button>("Center/Panel/Content/Restart");
		_audioSettings = GetNode<AudioSettings>("HUD/AudioSettings");
		_player.HealthChanged += OnHealthChanged;
		_player.Died += OnPlayerDied;
		_restartButton.Pressed += RestartGame;
		OnHealthChanged(_player.CurrentHp, _player.MaxHp);
		_countdown.MaxValue = SurvivalDuration;
		_countdown.Value = RemainingTime;
		_audioSettings.Opened += OnAudioSettingsOpened;
		_audioSettings.Closed += OnAudioSettingsClosed;
		_audio.StartRound();
	}

	public override void _PhysicsProcess(double delta)
	{
		if (IsRoundOver || GetTree().Paused)
			return;
		RemainingTime = Mathf.Max(RemainingTime - delta, 0.0);
		if (Mathf.IsZeroApprox((float)RemainingTime))
			RemainingTime = 0.0;
		_countdown.Value = RemainingTime;
		if (RemainingTime == 0.0)
			EndGame(_player.CurrentHp > 0 && !_player.IsDead);
	}

	private void OnHealthChanged(int currentHp, int maxHp) => _healthLabel.Text = $"× {currentHp}";
	private void OnPlayerDied() => EndGame(false);

	public void EndGame(bool won)
	{
		if (IsRoundOver)
			return;
		IsRoundOver = true;
		_resultTitle.Text = won ? "胜利！" : "游戏结束";
		_gameOver.Show();
		if (!_audioSettings.IsOpen())
			_restartButton.GrabFocus();
		_audio.FinishRound(won);
		GetTree().Paused = true;
	}

	public void RestartGame()
	{
		GetTree().Paused = false;
		GetTree().ReloadCurrentScene();
	}

	private void OnAudioSettingsOpened()
	{
		_pausedBeforeAudioSettings = GetTree().Paused;
		_audio.SetGameplayPaused(true);
		GetTree().Paused = true;
	}

	private void OnAudioSettingsClosed()
	{
		GetTree().Paused = _pausedBeforeAudioSettings || IsRoundOver;
		_audio.SetGameplayPaused(GetTree().Paused);
		if (IsRoundOver)
			_restartButton.GrabFocus();
	}

	public override void _ExitTree() => _audio.StopRound();
}
