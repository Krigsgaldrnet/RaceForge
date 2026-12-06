using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using RaceForge.Studio.Formats;
using RaceForge.Studio.Services;

namespace RaceForge.Studio.ViewModels;

public sealed class FrameRow
{
    public FrameRow(int index, string label)
    {
        Index = index;
        Label = label;
    }

    public int Index { get; }
    public string Label { get; }
    public override string ToString() => Label;
}


public sealed partial class ViewportViewModel
{
    private CustomClip _clip = new();
    private int _frameIndex = -1;
    private bool _playing;
    private DateTime _playStart;
    private DispatcherTimer? _playTimer;
    private string _frameStatus = "Add a frame to start a custom animation. The source model is not rewritten.";
    private string _liftText = "0";
    private string _turnText = "0";
    private string _frameMsText = "200";
    private string _fileSequenceNote = "No sequence is selected. The list shows sequences stored in this model.";
    private string _spellStatus = "Open a project, then load a spell file. This list does not invent spells.";
    private string _spellQuery = "";
    private string _racialId = "";
    private string _racialVisual = "";
    private string _racialNotes = "";
    private string _racialRow = "";
    private SpellHit? _selectedHit;
    private RacialSpell? _selectedRacial;
    private readonly List<RacialSpell> _racial = [];

    public ObservableCollection<FrameRow> Frames { get; } = [];
    public ObservableCollection<SpellHit> SpellHits { get; } = [];
    public ObservableCollection<RacialSpell> RacialList { get; } = [];

    public string SlotHelp => ArmorBox.Explain(_selectedSlot.Id);

    public string FrameStatus { get => _frameStatus; private set => SetProperty(ref _frameStatus, value); }
    public string LiftText { get => _liftText; set => SetProperty(ref _liftText, value); }
    public string TurnText { get => _turnText; set => SetProperty(ref _turnText, value); }
    public string FrameMsText { get => _frameMsText; set => SetProperty(ref _frameMsText, value); }
    public string FileSequenceNote { get => _fileSequenceNote; private set => SetProperty(ref _fileSequenceNote, value); }
    public string SpellStatus { get => _spellStatus; private set => SetProperty(ref _spellStatus, value); }
    public string SpellQuery { get => _spellQuery; set => SetProperty(ref _spellQuery, value); }
    public string RacialId { get => _racialId; set => SetProperty(ref _racialId, value); }
    public string RacialVisual { get => _racialVisual; set => SetProperty(ref _racialVisual, value); }
    public string RacialNotes { get => _racialNotes; set => SetProperty(ref _racialNotes, value); }
    public string RacialRow { get => _racialRow; set => SetProperty(ref _racialRow, value); }
    public bool FramesPlaying { get => _playing; private set => SetProperty(ref _playing, value); }

    public FrameRow? SelectedFrame
    {
        get => _frameIndex >= 0 && _frameIndex < Frames.Count ? Frames[_frameIndex] : null;
        set
        {
            if (value is null || value.Index == _frameIndex)
                return;
            StopFrames();
            ShowFrame(value.Index);
        }
    }

    public SpellHit? SelectedSpellHit
    {
        get => _selectedHit;
        set => SetProperty(ref _selectedHit, value);
    }

    public RacialSpell? SelectedRacial
    {
        get => _selectedRacial;
        set
        {
            if (!SetProperty(ref _selectedRacial, value))
                return;
            if (value is null)
            {
                RacialId = "";
                RacialVisual = "";
                RacialNotes = "";
                RacialRow = "";
                return;
            }
            RacialId = value.SpellId;
            RacialVisual = value.VisualSpellId;
            RacialNotes = value.Notes;
            RacialRow = value.RowText;
        }
    }

    private IRelayCommand? _previousFrame;
    private IRelayCommand? _nextFrame;
    private IRelayCommand? _addFrame;
    private IRelayCommand? _copyFrame;
    private IRelayCommand? _holdFrame;
    private IRelayCommand? _insertHalfway;
    private IRelayCommand? _swapWithPrevious;
    private IRelayCommand? _swapWithNext;
    private string _holdText = "2";
    private IRelayCommand? _deleteFrame;
    private IRelayCommand? _playFrames;
    private IRelayCommand? _pauseFrames;
    private IRelayCommand? _applyFrameBody;
    private IRelayCommand? _resetFrameBody;
    private IRelayCommand? _liftUp;
    private IRelayCommand? _lower;
    private IRelayCommand? _turnLeft;
    private IRelayCommand? _turnRight;
    private IRelayCommand? _boneXPlus;
    private IRelayCommand? _boneXMinus;
    private IRelayCommand? _boneYPlus;
    private IRelayCommand? _boneYMinus;
    private IRelayCommand? _boneZPlus;
    private IRelayCommand? _boneZMinus;
    private IRelayCommand? _boneMoveXPlus;
    private IRelayCommand? _boneMoveXMinus;
    private IRelayCommand? _boneMoveYPlus;
    private IRelayCommand? _boneMoveYMinus;
    private IRelayCommand? _boneMoveZPlus;
    private IRelayCommand? _boneMoveZMinus;
    private IRelayCommand? _drawBox;
    private IRelayCommand? _previewArmor;
    private IRelayCommand? _chooseHeadPoint;
    private IRelayCommand? _chooseShoulderLPoint;
    private IRelayCommand? _chooseShoulderRPoint;
    private IRelayCommand? _slotHeightPlus;
    private IRelayCommand? _slotHeightMinus;
    private IRelayCommand? _slotAnglePlus;
    private IRelayCommand? _slotAngleMinus;
    private IRelayCommand? _slotSizePlus;
    private IRelayCommand? _slotSizeMinus;
    private IRelayCommand? _playSequence;
    private IRelayCommand? _addSkeletonPoint;
    private IRelayCommand? _skeletonHigher;
    private IRelayCommand? _skeletonLower;
    private IRelayCommand? _skeletonXPlus;
    private IRelayCommand? _skeletonXMinus;
    private IRelayCommand? _skeletonYPlus;
    private IRelayCommand? _skeletonYMinus;
    private IRelayCommand? _parentSkeleton;
    private IRelayCommand? _clearSkeletonParent;
    private IRelayCommand? _deleteSkeletonPoint;
    private IRelayCommand? _nameSkeletonHead;
    private IRelayCommand? _nameSkeletonRoot;
    private IRelayCommand? _nameSkeletonChest;
    private IRelayCommand? _nameSkeletonWaist;
    private IRelayCommand? _nameSkeletonHandL;
    private IRelayCommand? _nameSkeletonHandR;
    private IRelayCommand? _nameSkeletonFootL;
    private IRelayCommand? _nameSkeletonFootR;
    private IRelayCommand? _nameSkeletonShoulderL;
    private IRelayCommand? _nameSkeletonShoulderR;
    private IRelayCommand? _editSd;
    private IRelayCommand? _editHd;
    private bool _sequencePlaying;
    private bool _sequencePaused;
    private uint _pausedAtMs;

    /// <summary>The time of the file sequence on screen, so a skeleton edit can redraw that same moment.</summary>
    private uint _shownMs;

    /// <summary>A file sequence is on screen (playing, paused, or stopped on its last pose).</summary>
    private bool SequenceShown => (_sequencePlaying || _sequencePaused) && _mesh is not null;

    /// <summary>The file sequence at <paramref name="timeMs"/>, with the skeleton edits laid over it.</summary>
    private TrackedPose? SequencePose(uint timeMs)
    {
        _shownMs = timeMs;
        return _mesh is null ? null : BoneTrackPlayback.At(_mesh, _sequenceIndex, timeMs, _adjustments);
    }
    private bool _loopSequence = true;
    private double _playbackSpeed = 1;
    private string _playbackSpeedLabel = "1x";
    private string _playbackClock = "0.00 s";
    private double _playbackProgress;
    private IRelayCommand? _togglePlay;
    private IRelayCommand? _stopSequence;
    private int _sequenceIndex = -1;
    private uint _sequenceDuration;
    private IRelayCommand? _slotXPlus;
    private IRelayCommand? _slotXMinus;
    private IRelayCommand? _slotYPlus;
    private IRelayCommand? _slotYMinus;
    private IRelayCommand? _slotZPlus;
    private IRelayCommand? _slotZMinus;
    private IRelayCommand? _slotBigger;
    private IRelayCommand? _slotScaleXPlus;
    private IRelayCommand? _slotScaleXMinus;
    private IRelayCommand? _slotScaleYPlus;
    private IRelayCommand? _slotScaleYMinus;
    private IRelayCommand? _slotScaleZPlus;
    private IRelayCommand? _slotScaleZMinus;
    private IRelayCommand? _resetSlot;
    private IRelayCommand? _slotSmaller;
    private IRelayCommand? _slotTurnXPlus;
    private IRelayCommand? _slotTurnXMinus;
    private IRelayCommand? _slotTurnYPlus;
    private IRelayCommand? _slotTurnYMinus;
    private IRelayCommand? _slotTurnZPlus;
    private IRelayCommand? _slotTurnZMinus;
    private IRelayCommand? _showAllParts;
    private IRelayCommand? _hideAllParts;
    private IRelayCommand? _resetFrameBones;
    private IRelayCommand? _selectParent;
    private IRelayCommand? _copyBoneToNext;
    private IRelayCommand? _copyBodyToNext;
    private IRelayCommand? _previousSequence;
    private IRelayCommand? _nextSequence;
    private IRelayCommand? _selectFootL;
    private IRelayCommand? _selectFootR;
    private IRelayCommand? _selectShoulderL;
    private IRelayCommand? _selectShoulderR;
    private IRelayCommand? _selectChest;
    private IRelayCommand? _selectWaist;
    private IRelayCommand? _selectHandL;
    private IRelayCommand? _selectHandR;
    private IRelayCommand? _selectHead;
    private IRelayCommand? _selectRoot;
    private IRelayCommand? _previousNamed;
    private IRelayCommand? _nextNamed;
    private IRelayCommand? _clearSpell;
    private IRelayCommand? _clearSequence;
    private IRelayCommand? _clearBone;
    private IRelayCommand? _clearPart;
    private IAsyncRelayCommand? _loadRetail;
    private IRelayCommand? _copySpell;
    private IRelayCommand? _removeRacial;
    private IRelayCommand? _saveRacial;

    public string HoldText
    {
        get => _holdText;
        set => SetProperty(ref _holdText, value);
    }

    public IRelayCommand PreviousFrameCommand => _previousFrame ??= new RelayCommand(PreviousFrame);
    public IRelayCommand NextFrameCommand => _nextFrame ??= new RelayCommand(NextFrame);
    public IRelayCommand AddFrameCommand => _addFrame ??= new RelayCommand(AddFrame);
    public IRelayCommand CopyFrameCommand => _copyFrame ??= new RelayCommand(CopyFrame);
    public IRelayCommand HoldFrameCommand => _holdFrame ??= new RelayCommand(HoldFrame);
    public IRelayCommand InsertHalfwayCommand => _insertHalfway ??= new RelayCommand(InsertHalfway);
    public IRelayCommand SwapWithPreviousCommand => _swapWithPrevious ??= new RelayCommand(SwapWithPrevious);
    public IRelayCommand SwapWithNextCommand => _swapWithNext ??= new RelayCommand(SwapWithNext);
    public IRelayCommand DeleteFrameCommand => _deleteFrame ??= new RelayCommand(DeleteFrame);
    public IRelayCommand PlayFramesCommand => _playFrames ??= new RelayCommand(PlayFrames);
    public IRelayCommand PauseFramesCommand => _pauseFrames ??= new RelayCommand(PausePlayback);
    public IRelayCommand ApplyFrameBodyCommand => _applyFrameBody ??= new RelayCommand(ApplyFrameBody);
    public IRelayCommand ResetFrameBodyCommand => _resetFrameBody ??= new RelayCommand(ResetFrameBody);
    public IRelayCommand LiftUpCommand => _liftUp ??= new RelayCommand(() => NudgeBody(0.25f, 0));
    public IRelayCommand LowerCommand => _lower ??= new RelayCommand(() => NudgeBody(-0.25f, 0));
    public IRelayCommand TurnRightCommand => _turnRight ??= new RelayCommand(() => NudgeBody(0, 15));
    public IRelayCommand TurnLeftCommand => _turnLeft ??= new RelayCommand(() => NudgeBody(0, -15));
    public IRelayCommand BoneXPlusCommand => _boneXPlus ??= new RelayCommand(() => NudgeBone(0, 15));
    public IRelayCommand BoneXMinusCommand => _boneXMinus ??= new RelayCommand(() => NudgeBone(0, -15));
    public IRelayCommand BoneYPlusCommand => _boneYPlus ??= new RelayCommand(() => NudgeBone(1, 15));
    public IRelayCommand BoneYMinusCommand => _boneYMinus ??= new RelayCommand(() => NudgeBone(1, -15));
    public IRelayCommand BoneZPlusCommand => _boneZPlus ??= new RelayCommand(() => NudgeBone(2, 15));
    public IRelayCommand BoneZMinusCommand => _boneZMinus ??= new RelayCommand(() => NudgeBone(2, -15));
    public IRelayCommand BoneMoveXPlusCommand => _boneMoveXPlus ??= new RelayCommand(() => NudgeBoneMove(0, 0.05f));
    public IRelayCommand BoneMoveXMinusCommand => _boneMoveXMinus ??= new RelayCommand(() => NudgeBoneMove(0, -0.05f));
    public IRelayCommand BoneMoveYPlusCommand => _boneMoveYPlus ??= new RelayCommand(() => NudgeBoneMove(1, 0.05f));
    public IRelayCommand BoneMoveYMinusCommand => _boneMoveYMinus ??= new RelayCommand(() => NudgeBoneMove(1, -0.05f));
    public IRelayCommand BoneMoveZPlusCommand => _boneMoveZPlus ??= new RelayCommand(() => NudgeBoneMove(2, 0.05f));
    public IRelayCommand BoneMoveZMinusCommand => _boneMoveZMinus ??= new RelayCommand(() => NudgeBoneMove(2, -0.05f));
    public IRelayCommand DrawBoxCommand => _drawBox ??= new RelayCommand(DrawBox);
    public IRelayCommand PreviewArmorCommand => _previewArmor ??= new RelayCommand(PreviewArmor);
    public IRelayCommand ChooseHeadPointCommand => _chooseHeadPoint ??= new RelayCommand(() => ChooseAttach("Head"));
    public IRelayCommand ChooseShoulderLPointCommand => _chooseShoulderLPoint ??= new RelayCommand(() => ChooseAttach("ShoulderL"));
    public IRelayCommand ChooseShoulderRPointCommand => _chooseShoulderRPoint ??= new RelayCommand(() => ChooseAttach("ShoulderR"));
    public IRelayCommand SlotHeightPlusCommand => _slotHeightPlus ??= new RelayCommand(() => NudgeSlot(2, 0.05f));
    public IRelayCommand SlotHeightMinusCommand => _slotHeightMinus ??= new RelayCommand(() => NudgeSlot(2, -0.05f));
    public IRelayCommand SlotAnglePlusCommand => _slotAnglePlus ??= new RelayCommand(() => NudgeSlotTurn(2, 15));
    public IRelayCommand SlotAngleMinusCommand => _slotAngleMinus ??= new RelayCommand(() => NudgeSlotTurn(2, -15));
    public IRelayCommand SlotSizePlusCommand => _slotSizePlus ??= new RelayCommand(() => NudgeSlotScale(0.1f));
    public IRelayCommand SlotSizeMinusCommand => _slotSizeMinus ??= new RelayCommand(() => NudgeSlotScale(-0.1f));
    public IRelayCommand PlaySequenceCommand => _playSequence ??= new RelayCommand(PlaySequence);
    public IRelayCommand TogglePlayCommand => _togglePlay ??= new RelayCommand(TogglePlay);
    public IRelayCommand StopSequenceCommand => _stopSequence ??= new RelayCommand(StopSequence);

    public bool SequencePlaying => _sequencePlaying;

    public string PlayGlyph => _sequencePlaying ? "\uE769" : "\uE768";

    public string PlayTip => _sequencePlaying ? "Pause on the current pose. Space does the same after you click the 3D view" : "Play the selected sequence. Space does the same after you click the 3D view";

    public bool LoopSequence
    {
        get => _loopSequence;
        set => SetProperty(ref _loopSequence, value);
    }

    public IReadOnlyList<string> PlaybackSpeeds { get; } = ["0.25x", "0.5x", "1x", "2x"];

    public string PlaybackSpeedLabel
    {
        get => _playbackSpeedLabel;
        set
        {
            if (value is null || !SetProperty(ref _playbackSpeedLabel, value))
                return;
            var at = SequenceElapsed();
            _playbackSpeed = value switch { "0.25x" => 0.25, "0.5x" => 0.5, "2x" => 2, _ => 1 };
            _playStart = DateTime.UtcNow - TimeSpan.FromMilliseconds(at / _playbackSpeed);
        }
    }

    public string PlaybackClock { get => _playbackClock; private set => SetProperty(ref _playbackClock, value); }

    public double PlaybackProgress { get => _playbackProgress; private set => SetProperty(ref _playbackProgress, value); }
    public IRelayCommand AddSkeletonPointCommand => _addSkeletonPoint ??= new RelayCommand(AddSkeletonPoint);
    public IRelayCommand SkeletonHigherCommand => _skeletonHigher ??= new RelayCommand(() => NudgeSkeletonPoint(2, 0.05f));
    public IRelayCommand SkeletonLowerCommand => _skeletonLower ??= new RelayCommand(() => NudgeSkeletonPoint(2, -0.05f));
    public IRelayCommand SkeletonXPlusCommand => _skeletonXPlus ??= new RelayCommand(() => NudgeSkeletonPoint(0, 0.05f));
    public IRelayCommand SkeletonXMinusCommand => _skeletonXMinus ??= new RelayCommand(() => NudgeSkeletonPoint(0, -0.05f));
    public IRelayCommand SkeletonYPlusCommand => _skeletonYPlus ??= new RelayCommand(() => NudgeSkeletonPoint(1, 0.05f));
    public IRelayCommand SkeletonYMinusCommand => _skeletonYMinus ??= new RelayCommand(() => NudgeSkeletonPoint(1, -0.05f));
    public IRelayCommand ParentSkeletonCommand => _parentSkeleton ??= new RelayCommand(ParentSkeletonPoint);
    public IRelayCommand ClearSkeletonParentCommand => _clearSkeletonParent ??= new RelayCommand(ClearSkeletonParent);
    public IRelayCommand DeleteSkeletonPointCommand => _deleteSkeletonPoint ??= new RelayCommand(DeleteSkeletonPoint);
    public IRelayCommand NameSkeletonHeadCommand => _nameSkeletonHead ??= new RelayCommand(() => NameSkeletonPoint("Head"));
    public IRelayCommand NameSkeletonRootCommand => _nameSkeletonRoot ??= new RelayCommand(() => NameSkeletonPoint("Root"));
    public IRelayCommand NameSkeletonChestCommand => _nameSkeletonChest ??= new RelayCommand(() => NameSkeletonPoint("Chest"));
    public IRelayCommand NameSkeletonWaistCommand => _nameSkeletonWaist ??= new RelayCommand(() => NameSkeletonPoint("Waist"));
    public IRelayCommand NameSkeletonHandLCommand => _nameSkeletonHandL ??= new RelayCommand(() => NameSkeletonPoint("HandL"));
    public IRelayCommand NameSkeletonHandRCommand => _nameSkeletonHandR ??= new RelayCommand(() => NameSkeletonPoint("HandR"));
    public IRelayCommand NameSkeletonFootLCommand => _nameSkeletonFootL ??= new RelayCommand(() => NameSkeletonPoint("FootL"));
    public IRelayCommand NameSkeletonFootRCommand => _nameSkeletonFootR ??= new RelayCommand(() => NameSkeletonPoint("FootR"));
    public IRelayCommand NameSkeletonShoulderLCommand => _nameSkeletonShoulderL ??= new RelayCommand(() => NameSkeletonPoint("ShoulderL"));
    public IRelayCommand NameSkeletonShoulderRCommand => _nameSkeletonShoulderR ??= new RelayCommand(() => NameSkeletonPoint("ShoulderR"));
    public IRelayCommand EditSdCommand => _editSd ??= new RelayCommand(() => SetModelDetail(false));
    public IRelayCommand EditHdCommand => _editHd ??= new RelayCommand(() => SetModelDetail(true));
    public IRelayCommand SlotXPlusCommand => _slotXPlus ??= new RelayCommand(() => NudgeSlot(0, 0.05f));
    public IRelayCommand SlotXMinusCommand => _slotXMinus ??= new RelayCommand(() => NudgeSlot(0, -0.05f));
    public IRelayCommand SlotYPlusCommand => _slotYPlus ??= new RelayCommand(() => NudgeSlot(1, 0.05f));
    public IRelayCommand SlotYMinusCommand => _slotYMinus ??= new RelayCommand(() => NudgeSlot(1, -0.05f));
    public IRelayCommand SlotZPlusCommand => _slotZPlus ??= new RelayCommand(() => NudgeSlot(2, 0.05f));
    public IRelayCommand SlotZMinusCommand => _slotZMinus ??= new RelayCommand(() => NudgeSlot(2, -0.05f));
    public IRelayCommand SlotBiggerCommand => _slotBigger ??= new RelayCommand(() => NudgeSlotScale(0.1f));
    public IRelayCommand SlotScaleXPlusCommand => _slotScaleXPlus ??= new RelayCommand(() => NudgeSlotScaleAxis(0, 0.1f));
    public IRelayCommand SlotScaleXMinusCommand => _slotScaleXMinus ??= new RelayCommand(() => NudgeSlotScaleAxis(0, -0.1f));
    public IRelayCommand SlotScaleYPlusCommand => _slotScaleYPlus ??= new RelayCommand(() => NudgeSlotScaleAxis(1, 0.1f));
    public IRelayCommand SlotScaleYMinusCommand => _slotScaleYMinus ??= new RelayCommand(() => NudgeSlotScaleAxis(1, -0.1f));
    public IRelayCommand SlotScaleZPlusCommand => _slotScaleZPlus ??= new RelayCommand(() => NudgeSlotScaleAxis(2, 0.1f));
    public IRelayCommand SlotScaleZMinusCommand => _slotScaleZMinus ??= new RelayCommand(() => NudgeSlotScaleAxis(2, -0.1f));
    public IRelayCommand ResetSlotPlacementCommand => _resetSlot ??= new RelayCommand(ResetSlotPlacement);
    public IRelayCommand SlotSmallerCommand => _slotSmaller ??= new RelayCommand(() => NudgeSlotScale(-0.1f));
    public IRelayCommand SlotTurnXPlusCommand => _slotTurnXPlus ??= new RelayCommand(() => NudgeSlotTurn(0, 15));
    public IRelayCommand SlotTurnXMinusCommand => _slotTurnXMinus ??= new RelayCommand(() => NudgeSlotTurn(0, -15));
    public IRelayCommand SlotTurnYPlusCommand => _slotTurnYPlus ??= new RelayCommand(() => NudgeSlotTurn(1, 15));
    public IRelayCommand SlotTurnYMinusCommand => _slotTurnYMinus ??= new RelayCommand(() => NudgeSlotTurn(1, -15));
    public IRelayCommand SlotTurnZPlusCommand => _slotTurnZPlus ??= new RelayCommand(() => NudgeSlotTurn(2, 15));
    public IRelayCommand SlotTurnZMinusCommand => _slotTurnZMinus ??= new RelayCommand(() => NudgeSlotTurn(2, -15));
    public IRelayCommand ShowAllPartsCommand => _showAllParts ??= new RelayCommand(ShowAllParts);
    public IRelayCommand HideAllPartsCommand => _hideAllParts ??= new RelayCommand(HideAllParts);
    public IRelayCommand ResetFrameBonesCommand => _resetFrameBones ??= new RelayCommand(ResetFrameBones);
    private IRelayCommand? _saveToFrame;
    public IRelayCommand SaveToFrameCommand => _saveToFrame ??= new RelayCommand(SaveToFrame);
    public IRelayCommand SelectParentBoneCommand => _selectParent ??= new RelayCommand(SelectParentBone);
    public IRelayCommand CopyBoneToNextCommand => _copyBoneToNext ??= new RelayCommand(CopyBoneToNext);
    public IRelayCommand CopyBodyToNextCommand => _copyBodyToNext ??= new RelayCommand(CopyBodyToNext);
    public IRelayCommand PreviousSequenceCommand => _previousSequence ??= new RelayCommand(() => StepSequence(-1));
    public IRelayCommand NextSequenceCommand => _nextSequence ??= new RelayCommand(() => StepSequence(1));
    public IRelayCommand SelectFootLCommand => _selectFootL ??= new RelayCommand(() => SelectKeyBone("FootL"));
    public IRelayCommand SelectFootRCommand => _selectFootR ??= new RelayCommand(() => SelectKeyBone("FootR"));
    public IRelayCommand SelectShoulderLCommand => _selectShoulderL ??= new RelayCommand(() => SelectKeyBone("ShoulderL"));
    public IRelayCommand SelectShoulderRCommand => _selectShoulderR ??= new RelayCommand(() => SelectKeyBone("ShoulderR"));
    public IRelayCommand SelectChestCommand => _selectChest ??= new RelayCommand(() => SelectKeyBone("Chest"));
    public IRelayCommand SelectWaistCommand => _selectWaist ??= new RelayCommand(() => SelectKeyBone("Waist"));
    public IRelayCommand SelectHandLCommand => _selectHandL ??= new RelayCommand(() => SelectKeyBone("HandL"));
    public IRelayCommand SelectHandRCommand => _selectHandR ??= new RelayCommand(() => SelectKeyBone("HandR"));
    public IRelayCommand SelectHeadCommand => _selectHead ??= new RelayCommand(() => SelectKeyBone("Head"));
    public IRelayCommand SelectRootCommand => _selectRoot ??= new RelayCommand(() => SelectKeyBone("Root"));
    public IRelayCommand PreviousNamedBoneCommand => _previousNamed ??= new RelayCommand(() => StepNamedBone(-1));
    public IRelayCommand NextNamedBoneCommand => _nextNamed ??= new RelayCommand(() => StepNamedBone(1));
    public IRelayCommand ClearSpellQueryCommand => _clearSpell ??= new RelayCommand(() => SpellQuery = "");
    public IRelayCommand ClearSequenceFilterCommand => _clearSequence ??= new RelayCommand(() => SequenceFilter = "");
    public IRelayCommand ClearBoneFilterCommand => _clearBone ??= new RelayCommand(() => BoneFilter = "");
    public IRelayCommand ClearPartFilterCommand => _clearPart ??= new RelayCommand(() => GeosetFilter = "");
    public IAsyncRelayCommand LoadRetailSpellsCommand => _loadRetail ??= new AsyncRelayCommand(LoadRetailSpells);
    public IRelayCommand CopySpellCommand => _copySpell ??= new RelayCommand(CopySpell);
    public IRelayCommand RemoveRacialCommand => _removeRacial ??= new RelayCommand(RemoveRacial);
    public IRelayCommand SaveRacialCommand => _saveRacial ??= new RelayCommand(SaveRacial);

    private void LoadClip()
    {
        _clip = CustomAnimation.Load(_session.Projects.DirectoryPath, _path, _clipRelative);
        if (_clip.Frames.Count == 0 && _adjustments.Count > 0 && _clipRelative is null)
        {
            _clip.Frames.Add(new AnimFrame
            {
                Bones = _adjustments.Select(CopyBone).ToList()
            });
        }
        _frameMsText = _clip.MillisecondsPerFrame.ToString(CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(FrameMsText));
        RebuildFrames();
        if (_clip.Frames.Count > 0)
            ShowFrame(0);
        else
        {
            _frameIndex = -1;
            _liftZ = 0;
            _turnDegrees = 0;
            FrameStatus = _mesh is { Bones.Count: 0 }
                ? "This model has no bone records. Add a frame, then raise or turn the whole model."
                : "Add a frame to start a custom animation. The source model is not rewritten.";
        }
    }

    private void PreviousFrame()
    {
        if (_frameIndex <= 0)
        {
            FrameStatus = _clip.Frames.Count == 0 ? "Add a frame first." : "Frame 1 is the first pose.";
            return;
        }
        StopFrames();
        ShowFrame(_frameIndex - 1);
    }

    private void NextFrame()
    {
        if (_frameIndex < 0 || _frameIndex >= _clip.Frames.Count - 1)
        {
            FrameStatus = "Add another frame to move past this pose.";
            return;
        }
        StopFrames();
        ShowFrame(_frameIndex + 1);
    }

    private void AddFrame()
    {
        if (_mesh is null)
        {
            FrameStatus = "Load a model before adding a frame.";
            return;
        }
        ReadBodyFields();
        _clip.Model = Path.GetFullPath(_path ?? _mesh.SourcePath);
        _clip.Frames.Add(new AnimFrame
        {
            LiftZ = _liftZ,
            TurnDegrees = _turnDegrees,
            Bones = _adjustments.Select(CopyBone).ToList()
        });
        RebuildFrames();
        ShowFrame(_clip.Frames.Count - 1);
        SaveClip();
    }

    private void CopyFrame()
    {
        if (_frameIndex < 0 || _frameIndex >= _clip.Frames.Count)
        {
            FrameStatus = "Select a frame to copy.";
            return;
        }
        var source = _clip.Frames[_frameIndex];
        var insertAt = _frameIndex + 1;
        _clip.Frames.Insert(insertAt, new AnimFrame
        {
            LiftZ = source.LiftZ,
            TurnDegrees = source.TurnDegrees,
            Bones = source.Bones.Select(CopyBone).ToList()
        });
        RebuildFrames();
        ShowFrame(insertAt);
        SaveClip();
    }

    private void SwapWithPrevious()
    {
        if (_frameIndex <= 0 || !CustomAnimation.TrySwap(_clip.Frames, _frameIndex - 1))
        {
            FrameStatus = "Select a frame after the first one. Then it trades places with the frame before it.";
            return;
        }
        var movedTo = _frameIndex - 1;
        RebuildFrames();
        ShowFrame(movedTo);
        SaveClip();
        FrameStatus = $"This pose is now frame {movedTo + 1}. The source model was not rewritten.";
    }

    private void SwapWithNext()
    {
        if (!CustomAnimation.TrySwap(_clip.Frames, _frameIndex))
        {
            FrameStatus = "Select a frame that has another frame after it. Then the two poses trade places.";
            return;
        }
        var movedTo = _frameIndex + 1;
        RebuildFrames();
        ShowFrame(movedTo);
        SaveClip();
        FrameStatus = $"This pose is now frame {movedTo + 1}. The source model was not rewritten.";
    }

    private void InsertHalfway()
    {
        if (_frameIndex < 0 || _frameIndex + 1 >= _clip.Frames.Count)
        {
            FrameStatus = "Select a frame that has another frame after it. A halfway pose is inserted between them.";
            return;
        }
        var blend = CustomAnimation.Blend(_clip.Frames[_frameIndex], _clip.Frames[_frameIndex + 1], 0.5f);
        var insertAt = _frameIndex + 1;
        _clip.Frames.Insert(insertAt, new AnimFrame
        {
            LiftZ = blend.LiftZ,
            TurnDegrees = blend.TurnDegrees,
            Bones = blend.Bones.Select(CopyBone).ToList()
        });
        RebuildFrames();
        ShowFrame(insertAt);
        SaveClip();
        FrameStatus = $"Inserted the halfway pose as frame {insertAt + 1}. It is the blend Play already uses. The source model was not rewritten.";
    }

    private void HoldFrame()
    {
        if (_frameIndex < 0 || _frameIndex >= _clip.Frames.Count)
        {
            FrameStatus = "Select a frame to hold.";
            return;
        }
        if (!int.TryParse(_holdText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var copies))
        {
            FrameStatus = "Hold needs a whole number from 1 to 60. That many copies of this pose are inserted after it.";
            return;
        }
        var added = CustomAnimation.InsertCopies(_clip.Frames, _frameIndex, copies);
        if (added == 0)
        {
            FrameStatus = "Hold needs a whole number from 1 to 60. That many copies of this pose are inserted after it.";
            return;
        }
        RebuildFrames();
        ShowFrame(_frameIndex);
        SaveClip();
        FrameStatus = added == 1
            ? "Held this pose for 1 more frame. The source model was not rewritten."
            : $"Held this pose for {added} more frames. The source model was not rewritten.";
    }

    private void DeleteFrame()
    {
        if (_frameIndex < 0 || _frameIndex >= _clip.Frames.Count)
            return;
        StopFrames();
        _clip.Frames.RemoveAt(_frameIndex);
        RebuildFrames();
        if (_clip.Frames.Count == 0)
        {
            _frameIndex = -1;
            _liftZ = 0;
            _turnDegrees = 0;
            ApplyPose(true);
            FrameStatus = "No frames remain. The bind pose is on screen.";
        }
        else
            ShowFrame(Math.Min(_frameIndex, _clip.Frames.Count - 1));
        SaveClip();
    }

    private void ResetFrameBody()
    {
        if (_frameIndex < 0 || _frameIndex >= _clip.Frames.Count)
        {
            FrameStatus = "Add a frame first. Then raise and turn can be cleared.";
            return;
        }
        _liftZ = 0;
        _turnDegrees = 0;
        LiftText = Format(0);
        TurnText = Format(0);
        var frame = _clip.Frames[_frameIndex];
        frame.LiftZ = 0;
        frame.TurnDegrees = 0;
        ApplyPose(true);
        RebuildFrames();
        SaveClip();
        FrameStatus = $"Frame {_frameIndex + 1} is back on the ground and facing forward. Its bone pose was kept. The source model was not rewritten.";
    }

    private void ApplyFrameBody()
    {
        if (_frameIndex < 0 || _frameIndex >= _clip.Frames.Count)
        {
            FrameStatus = "Add a frame first. Then set Raise and Turn.";
            return;
        }
        if (!ReadBodyFields())
            return;
        var frame = _clip.Frames[_frameIndex];
        frame.LiftZ = _liftZ;
        frame.TurnDegrees = _turnDegrees;
        ApplyPose(true);
        SaveClip();
        FrameStatus = $"Frame {_frameIndex + 1} raises {_liftZ.ToString("0.###", CultureInfo.InvariantCulture)} and turns {_turnDegrees.ToString("0.###", CultureInfo.InvariantCulture)} degrees. The source model was not rewritten.";
        RebuildFrames();
    }

    private void NudgeBody(float lift, float turn)
    {
        if (_frameIndex < 0 || _frameIndex >= _clip.Frames.Count)
        {
            FrameStatus = "Add a frame first. Then lift or turn it.";
            return;
        }
        if (!ReadBodyFields())
            return;
        _liftZ += lift;
        _turnDegrees += turn;
        LiftText = _liftZ.ToString("0.###", CultureInfo.InvariantCulture);
        TurnText = _turnDegrees.ToString("0.###", CultureInfo.InvariantCulture);
        ApplyFrameBody();
    }

    private void NudgeBone(int axis, float degrees)
    {
        if (!TryComponent(_boneRotationXText, "Bone rotation X", out var rx)
            || !TryComponent(_boneRotationYText, "Bone rotation Y", out var ry)
            || !TryComponent(_boneRotationZText, "Bone rotation Z", out var rz)
            || !TryComponent(_boneTranslationXText, "Bone translation X", out var tx)
            || !TryComponent(_boneTranslationYText, "Bone translation Y", out var ty)
            || !TryComponent(_boneTranslationZText, "Bone translation Z", out var tz))
            return;
        if (axis == 0)
            rx += degrees;
        else if (axis == 1)
            ry += degrees;
        else
            rz += degrees;
        BoneRotationXText = Format(rx);
        BoneRotationYText = Format(ry);
        BoneRotationZText = Format(rz);
        BoneTranslationXText = Format(tx);
        BoneTranslationYText = Format(ty);
        BoneTranslationZText = Format(tz);
        CommitBonePose(BoneRotationXText, BoneRotationYText, BoneRotationZText, BoneTranslationXText, BoneTranslationYText, BoneTranslationZText);
    }

    private void CopyBodyToNext()
    {
        if (_frameIndex < 0 || _frameIndex + 1 >= _clip.Frames.Count)
        {
            FrameStatus = "Add a frame after this one. Then raise and turn can be copied onto it.";
            return;
        }
        if (!ReadBodyFields())
            return;
        var current = _clip.Frames[_frameIndex];
        current.LiftZ = _liftZ;
        current.TurnDegrees = _turnDegrees;
        var next = _clip.Frames[_frameIndex + 1];
        next.LiftZ = _liftZ;
        next.TurnDegrees = _turnDegrees;
        ApplyPose(true);
        RebuildFrames();
        SaveClip();
        FrameStatus = $"Copied raise {_liftZ.ToString("0.###", CultureInfo.InvariantCulture)} and turn {_turnDegrees.ToString("0.###", CultureInfo.InvariantCulture)} onto frame {_frameIndex + 2}. That frame's bones were left as they were. The source model was not rewritten.";
    }

    private void CopyBoneToNext()
    {
        if (_selectedBone is null)
        {
            FrameStatus = "Select a bone first. Then it can be copied onto the next frame.";
            return;
        }
        if (_frameIndex < 0 || _frameIndex + 1 >= _clip.Frames.Count)
        {
            FrameStatus = "Add a frame after this one. Then this bone can be copied onto it.";
            return;
        }
        if (!TryComponent(BoneRotationXText, "Bone rotation X", out var rx)
            || !TryComponent(BoneRotationYText, "Bone rotation Y", out var ry)
            || !TryComponent(BoneRotationZText, "Bone rotation Z", out var rz)
            || !TryComponent(BoneTranslationXText, "Bone translation X", out var tx)
            || !TryComponent(BoneTranslationYText, "Bone translation Y", out var ty)
            || !TryComponent(BoneTranslationZText, "Bone translation Z", out var tz))
            return;
        CommitBonePose(BoneRotationXText, BoneRotationYText, BoneRotationZText, BoneTranslationXText, BoneTranslationYText, BoneTranslationZText);
        CustomAnimation.ReplaceBone(_clip.Frames[_frameIndex + 1], new BoneAdjustment
        {
            Index = _selectedBone.Index,
            RotationX = rx,
            RotationY = ry,
            RotationZ = rz,
            TranslationX = tx,
            TranslationY = ty,
            TranslationZ = tz
        });
        RebuildFrames();
        SaveClip();
        FrameStatus = $"Copied bone {_selectedBone.Index} onto frame {_frameIndex + 2}. This frame is still on screen. The source model was not rewritten.";
    }

    private void ResetFrameBones()
    {
        if (_frameIndex < 0 || _frameIndex >= _clip.Frames.Count)
        {
            FrameStatus = "Add a frame first. Then its bone pose can be cleared.";
            return;
        }
        _adjustments.Clear();
        BoneRotationXText = Format(0);
        BoneRotationYText = Format(0);
        BoneRotationZText = Format(0);
        BoneTranslationXText = Format(0);
        BoneTranslationYText = Format(0);
        BoneTranslationZText = Format(0);
        ApplyPose(true);
        RememberFrameBones();
        FrameStatus = $"Frame {_frameIndex + 1} is back to the bind pose. Raise and Turn were kept. The source model was not rewritten.";
    }

    private void NudgeBoneMove(int axis, float delta)
    {
        if (!TryComponent(_boneRotationXText, "Bone rotation X", out var rx)
            || !TryComponent(_boneRotationYText, "Bone rotation Y", out var ry)
            || !TryComponent(_boneRotationZText, "Bone rotation Z", out var rz)
            || !TryComponent(_boneTranslationXText, "Bone translation X", out var tx)
            || !TryComponent(_boneTranslationYText, "Bone translation Y", out var ty)
            || !TryComponent(_boneTranslationZText, "Bone translation Z", out var tz))
            return;
        if (axis == 0)
            tx += delta;
        else if (axis == 1)
            ty += delta;
        else
            tz += delta;
        BoneRotationXText = Format(rx);
        BoneRotationYText = Format(ry);
        BoneRotationZText = Format(rz);
        BoneTranslationXText = Format(tx);
        BoneTranslationYText = Format(ty);
        BoneTranslationZText = Format(tz);
        CommitBonePose(BoneRotationXText, BoneRotationYText, BoneRotationZText, BoneTranslationXText, BoneTranslationYText, BoneTranslationZText);
    }

    private void ResetSlotPlacement()
    {
        WriteSlot(0, 0, 0, 0, 0, 0, 1, 1, 1);
        if (CanEditSlots)
            SlotStatus = $"{_selectedSlot.Label} is back to position 0, rotation 0, and scale 1. The piece stays attached. The source model was not rewritten.";
    }

    private void NudgeSlot(int axis, float delta)
    {
        if (!ReadSlot(out var px, out var py, out var pz, out var rx, out var ry, out var rz, out var sx, out var sy, out var sz))
            return;
        if (axis == 0)
            px += delta;
        else if (axis == 1)
            py += delta;
        else
            pz += delta;
        WriteSlot(px, py, pz, rx, ry, rz, sx, sy, sz);
    }

    private void NudgeSlotScale(float delta)
    {
        if (!ReadSlot(out var px, out var py, out var pz, out var rx, out var ry, out var rz, out var sx, out var sy, out var sz))
            return;
        WriteSlot(px, py, pz, rx, ry, rz, sx + delta, sy + delta, sz + delta);
    }

    private void NudgeSlotScaleAxis(int axis, float delta)
    {
        if (!ReadSlot(out var px, out var py, out var pz, out var rx, out var ry, out var rz, out var sx, out var sy, out var sz))
            return;
        if (axis == 0)
            sx += delta;
        else if (axis == 1)
            sy += delta;
        else
            sz += delta;
        WriteSlot(px, py, pz, rx, ry, rz, sx, sy, sz);
    }

    private void NudgeSlotTurn(int axis, float degrees)
    {
        if (!ReadSlot(out var px, out var py, out var pz, out var rx, out var ry, out var rz, out var sx, out var sy, out var sz))
            return;
        if (axis == 0)
            rx += degrees;
        else if (axis == 1)
            ry += degrees;
        else
            rz += degrees;
        WriteSlot(px, py, pz, rx, ry, rz, sx, sy, sz);
    }

    private bool ReadSlot(out float px, out float py, out float pz, out float rx, out float ry, out float rz, out float sx, out float sy, out float sz)
    {
        px = py = pz = rx = ry = rz = sx = sy = sz = 0;
        return TrySlot(_slotPositionXText, "Slot position X", out px)
            && TrySlot(_slotPositionYText, "Slot position Y", out py)
            && TrySlot(_slotPositionZText, "Slot position Z", out pz)
            && TrySlot(_slotRotationXText, "Slot rotation X", out rx)
            && TrySlot(_slotRotationYText, "Slot rotation Y", out ry)
            && TrySlot(_slotRotationZText, "Slot rotation Z", out rz)
            && TrySlot(_slotScaleXText, "Slot scale X", out sx)
            && TrySlot(_slotScaleYText, "Slot scale Y", out sy)
            && TrySlot(_slotScaleZText, "Slot scale Z", out sz);
    }

    private void WriteSlot(float px, float py, float pz, float rx, float ry, float rz, float sx, float sy, float sz)
    {
        SlotPositionXText = Format(px);
        SlotPositionYText = Format(py);
        SlotPositionZText = Format(pz);
        SlotRotationXText = Format(rx);
        SlotRotationYText = Format(ry);
        SlotRotationZText = Format(rz);
        SlotScaleXText = Format(sx);
        SlotScaleYText = Format(sy);
        SlotScaleZText = Format(sz);
        CommitSlotTexts(SlotPositionXText, SlotPositionYText, SlotPositionZText, SlotRotationXText, SlotRotationYText, SlotRotationZText, SlotScaleXText, SlotScaleYText, SlotScaleZText);
    }

    private void PlaySequence()
    {
        if (_mesh is null || _selectedSequence is null)
        {
            FileSequenceNote = "Select a sequence stored in this model.";
            return;
        }
        var decision = BoneTrackPlayback.Decide(_mesh, _selectedSequence.Index);
        FileSequenceNote = decision.Message;
        if (!decision.Ready)
            return;
        var duration = _mesh.Sequences[decision.SequenceIndex].DurationMs;
        var resumeAt = _sequencePaused && _sequenceIndex == decision.SequenceIndex && _pausedAtMs < duration
            ? _pausedAtMs
            : 0u;
        StopFrameClock();
        _sequenceIndex = decision.SequenceIndex;
        var posed = SequencePose(resumeAt);
        if (posed is null)
        {
            FileSequenceNote = "The tracks could not be sampled. Playback stays stopped so the bind pose is not shown as the animation.";
            return;
        }
        _sequenceDuration = duration;
        _playStart = DateTime.UtcNow - TimeSpan.FromMilliseconds(resumeAt);
        _playTimer ??= new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _playTimer.Tick -= OnPlayTick;
        _playTimer.Tick += OnPlayTick;
        _playTimer.Start();
        SetSequencePlaying(true);
        ShowTrackedPose(posed);
        ShowClock(resumeAt);
        FileSequenceNote = $"Playing {_mesh.Sequences[decision.SequenceIndex].MenuLabel}. The mesh follows the bone tracks stored in the file.";
    }

    private void PausePlayback()
    {
        if (_sequencePlaying)
        {
            _playTimer?.Stop();
            _pausedAtMs = SequenceElapsed();
            _sequencePaused = true;
            SetSequencePlaying(false);
            FileSequenceNote = "Paused on the sampled pose. This is not the bind pose. Play continues from here.";
            return;
        }
        StopFrames();
    }

    private void TogglePlay()
    {
        if (_sequencePlaying)
            PausePlayback();
        else
            PlaySequence();
    }

    private void StopSequence()
    {
        var wasShown = _sequencePlaying || _sequencePaused;
        StopFrameClock();
        ShowClock(0);
        if (!wasShown || _mesh is null)
            return;
        ApplyPose(true);
        FileSequenceNote = "Stopped. The mesh is back on the pose you edit, which starts as the bind pose.";
    }

    private void StopFrameClock()
    {
        _playTimer?.Stop();
        if (_playing)
        {
            _playing = false;
            OnPropertyChanged(nameof(FramesPlaying));
        }
        _sequencePaused = false;
        _pausedAtMs = 0;
        SetSequencePlaying(false);
    }

    private void SetSequencePlaying(bool value)
    {
        if (_sequencePlaying == value)
            return;
        _sequencePlaying = value;
        OnPropertyChanged(nameof(SequencePlaying));
        OnPropertyChanged(nameof(PlayGlyph));
        OnPropertyChanged(nameof(PlayTip));
    }

    private uint SequenceElapsed()
    {
        var elapsed = (DateTime.UtcNow - _playStart).TotalMilliseconds * _playbackSpeed;
        return (uint)Math.Clamp(elapsed, 0, uint.MaxValue);
    }

    private void ShowClock(uint elapsedMs)
    {
        var total = _sequenceDuration;
        PlaybackProgress = total == 0 ? 0 : Math.Clamp(elapsedMs / (double)total, 0, 1);
        PlaybackClock = total == 0
            ? "0.00 s"
            : string.Create(CultureInfo.InvariantCulture, $"{Math.Min(elapsedMs, total) / 1000.0:0.00} / {total / 1000.0:0.00} s");
    }

    private void PlayFrames()
    {
        if (_clip.Frames.Count < 2)
        {
            FrameStatus = _clip.Frames.Count == 0
                ? "Add at least two frames. Play blends from one pose to the next."
                : "One frame is a still pose. Add a second frame, for example a jump or a swing, then play.";
            return;
        }
        if (!int.TryParse(_frameMsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var frameMs) || frameMs <= 0)
        {
            FrameStatus = "Milliseconds per frame needs a whole number above zero.";
            return;
        }
        _clip.MillisecondsPerFrame = frameMs;
        ReadBodyFields();
        StopFrameClock();
        _playing = true;
        OnPropertyChanged(nameof(FramesPlaying));
        _playStart = DateTime.UtcNow;
        _playTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _playTimer.Tick -= OnPlayTick;
        _playTimer.Tick += OnPlayTick;
        _playTimer.Start();
        FrameStatus = _loopSequence
            ? "Playing the frames you posed, looping (turn off Loop above the view to play once). Pause stops on the nearest frame."
            : "Playing the frames you posed, once. Pause stops on the nearest frame.";
    }

    private void StopFrames()
    {
        _playTimer?.Stop();
        if (_sequencePlaying)
        {
            _pausedAtMs = SequenceElapsed();
            _sequencePaused = true;
            SetSequencePlaying(false);
            FileSequenceNote = "Paused on the sampled pose. This is not the bind pose. Play continues from here.";
            return;
        }
        if (!_playing)
            return;
        _playing = false;
        OnPropertyChanged(nameof(FramesPlaying));
        if (_clip.Frames.Count == 0)
            return;
        var span = Math.Max(1, _clip.MillisecondsPerFrame) / 1000f;
        var seconds = (DateTime.UtcNow - _playStart).TotalSeconds;
        var index = (int)Math.Round(seconds / span);
        ShowFrame(Math.Clamp(index, 0, _clip.Frames.Count - 1));
    }

    private void OnPlayTick(object? sender, EventArgs e)
    {
        if (_sequencePlaying)
        {
            if (_mesh is null)
            {
                SetSequencePlaying(false);
                _playTimer?.Stop();
                return;
            }
            var elapsed = SequenceElapsed();
            var done = elapsed >= _sequenceDuration;
            if (done && _loopSequence && _sequenceDuration > 0)
            {
                elapsed %= _sequenceDuration;
                _playStart = DateTime.UtcNow - TimeSpan.FromMilliseconds(elapsed / _playbackSpeed);
                done = false;
            }
            var posed = SequencePose(done ? _sequenceDuration : elapsed);
            if (posed is null)
            {
                SetSequencePlaying(false);
                _playTimer?.Stop();
                FileSequenceNote = "Playback stopped because the tracks could not be sampled. The bind pose was not substituted.";
                ApplyPose(true);
                return;
            }
            ShowTrackedPose(posed);
            ShowClock(done ? _sequenceDuration : elapsed);
            if (!done)
                return;
            SetSequencePlaying(false);
            _playTimer?.Stop();
            // Held like a pause on the last pose, so skeleton edits still show on it and Play starts over.
            _sequencePaused = true;
            _pausedAtMs = _sequenceDuration;
            FileSequenceNote = "Playback stopped at the end of the sequence. The mesh is the last sampled pose, not the bind pose.";
            return;
        }
        if (_mesh is null || _clip.Frames.Count < 2)
        {
            StopFrames();
            return;
        }
        var span = Math.Max(1, _clip.MillisecondsPerFrame) / 1000f;
        var max = span * (_clip.Frames.Count - 1);
        var seconds = (float)(DateTime.UtcNow - _playStart).TotalSeconds;
        if (seconds >= max && _loopSequence && max > 0)
        {
            seconds %= max;
            _playStart = DateTime.UtcNow - TimeSpan.FromSeconds(seconds);
        }
        if (seconds >= max)
        {
            ShowFrame(_clip.Frames.Count - 1);
            _playing = false;
            OnPropertyChanged(nameof(FramesPlaying));
            _playTimer?.Stop();
            FrameStatus = "The last frame is on screen.";
            return;
        }
        var sample = CustomAnimation.At(_clip, seconds);
        var shown = Math.Clamp((int)(seconds / span), 0, _clip.Frames.Count - 1);
        if (shown != _frameIndex)
        {
            _frameIndex = shown;
            OnPropertyChanged(nameof(SelectedFrame));
        }
        _adjustments.Clear();
        _adjustments.AddRange(sample.Bones);
        _liftZ = sample.LiftZ;
        _turnDegrees = sample.TurnDegrees;
        ApplyPose(true);
    }

    private void ShowFrame(int index)
    {
        if (index < 0 || index >= _clip.Frames.Count)
            return;
        // One of your own frames replaces a file sequence on screen rather than being laid over it.
        if (SequenceShown)
            StopFrameClock();
        _frameIndex = index;
        var frame = _clip.Frames[index];
        _adjustments.Clear();
        _adjustments.AddRange(frame.Bones.Select(CopyBone));
        _liftZ = frame.LiftZ;
        _turnDegrees = frame.TurnDegrees;
        LiftText = _liftZ.ToString("0.###", CultureInfo.InvariantCulture);
        TurnText = _turnDegrees.ToString("0.###", CultureInfo.InvariantCulture);
        OnPropertyChanged(nameof(LiftText));
        OnPropertyChanged(nameof(TurnText));
        OnPropertyChanged(nameof(SelectedFrame));
        ApplyPose(true);
        var bones = _mesh is { Bones.Count: > 0 }
            ? "Edit the selected bone, then the numbers stay on this frame."
            : "This model has no bones, so this frame moves the whole model.";
        FrameStatus = $"Frame {index + 1} of {_clip.Frames.Count}. Raise is Z. Turn is degrees around Z. {bones}";
    }

    /// <summary>Save to frame: the bones as moved by hand in the view become the selected frame's pose.</summary>
    private void SaveToFrame()
    {
        if (_frameIndex < 0 || _frameIndex >= _clip.Frames.Count)
        {
            FrameStatus = _clip.Frames.Count == 0
                ? "Add a frame first, move the bones, then Save to frame."
                : "Select the frame to save into, move the bones, then Save to frame.";
            return;
        }
        RememberFrameBones();
        RebuildFrames();
        FrameStatus = $"Saved the bones on screen to frame {_frameIndex + 1}. Select another frame (or Add frame) and move the bones for the next pose.";
    }

    private void RememberFrameBones()
    {
        if (_frameIndex < 0 || _frameIndex >= _clip.Frames.Count)
            return;
        _clip.Frames[_frameIndex].Bones = _adjustments.Select(CopyBone).ToList();
        _clip.Frames[_frameIndex].LiftZ = _liftZ;
        _clip.Frames[_frameIndex].TurnDegrees = _turnDegrees;
        SaveClip();
    }

    private void RebuildFrames()
    {
        Frames.Clear();
        for (var i = 0; i < _clip.Frames.Count; i++)
        {
            var frame = _clip.Frames[i];
            Frames.Add(new FrameRow(i, CustomAnimation.FrameLabel(i, frame)));
        }
        OnPropertyChanged(nameof(SelectedFrame));
    }

    private void SaveClip()
    {
        if (int.TryParse(_frameMsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) && ms > 0)
            _clip.MillisecondsPerFrame = ms;
        var directory = _session.Projects.DirectoryPath;
        if (directory is null)
        {
            FrameStatus += " It is not saved, because no project is open.";
            return;
        }
        if (string.IsNullOrWhiteSpace(_clip.Model) && _path is not null)
            _clip.Model = Path.GetFullPath(_path);
        var path = CustomAnimation.Save(directory, _clip, _clipRelative);
        if (path is not null && _clip.Frames.Count > 0)
            FrameStatus = $"Frames are stored in {path}. The source model was not rewritten.";
    }

    private bool ReadBodyFields()
    {
        if (!MeshEditHistory.TryParseNumber(_liftText, out var lift))
        {
            FrameStatus = "Raise needs a number. Positive Z lifts the model.";
            return false;
        }
        if (!MeshEditHistory.TryParseNumber(_turnText, out var turn))
        {
            FrameStatus = "Turn needs a number, in degrees around Z.";
            return false;
        }
        _liftZ = lift;
        _turnDegrees = turn;
        return true;
    }

    private void DrawBox()
    {
        if (_armor is null || _armor.Blocked)
        {
            SlotStatus = _armor?.LastError ?? "Open a project before drawing an armor box.";
            return;
        }
        var current = _armor.Get(_selectedSlot.Id);
        _armor.Commit(_selectedSlot.Id, current with { ModelPath = ArmorBox.PathToken });
        SlotStatus = $"{_selectedSlot.Label} is a box you can move. It is not an item from the client. {ArmorBox.Explain(_selectedSlot.Id)}";
    }

    private void LoadRacial()
    {
        _racial.Clear();
        _racial.AddRange(RacialSpells.Load(_session.Projects.DirectoryPath));
        RacialList.Clear();
        foreach (var spell in _racial)
            RacialList.Add(spell);
        if (_session.Projects.DirectoryPath is null)
            SpellStatus = "Open a project to store copied spells. Nothing is written to the client.";
    }

    private async Task LoadRetailSpells()
    {
        var listfile = WoWListfile.Find();
        if (listfile is null)
        {
            SpellStatus = "No listfile.txt was found, so the retail spell-name file was not opened.";
            return;
        }
        SpellStatus = "Looking up dbfilesclient/spellname.db2 in the local client.";
        var result = await Task.Run(() =>
        {
            var id = WoWListfile.FileDataId(listfile, "dbfilesclient/spellname.db2");
            if (id is null)
                return (false, "dbfilesclient/spellname.db2 is not in the listfile. No spells were listed.", (IReadOnlyList<SpellHit>)[]);
            var install = CascLocalService.ResolveInstall(_session.Settings.Current.WowClientPath);
            if (install is null)
                return (false, "No WoW client was found. Set it in Settings. No spells were listed.", (IReadOnlyList<SpellHit>)[]);
            if (!CascLocalService.HasBuildInfo(install))
                return (false, "This client keeps its spells in Spell.dbc inside its MPQ archives, not in retail's spellname.db2. Search a Spell.dbc or a server .sql file instead.", (IReadOnlyList<SpellHit>)[]);
            var opened = _session.Casc.Open(install);
            if (!opened.Opened)
                return (false, opened.Message, (IReadOnlyList<SpellHit>)[]);
            var root = _session.Casc.Extract(".root");
            if (!root.Ok || root.CachePath is null)
                return (false, root.Message, (IReadOnlyList<SpellHit>)[]);
            _session.Casc.RememberRoot(File.ReadAllBytes(root.CachePath));
            var file = _session.Casc.ExtractFileData(id.Value, "dbfilesclient/spellname.db2");
            if (!file.Ok || file.CachePath is null)
                return (false, file.Message, (IReadOnlyList<SpellHit>)[]);
            return RacialSpells.ReadTable(file.CachePath, _spellQuery);
        });
        ShowSpellHits(result.Item2, result.Item3);
    }

    public void ReadSpellFile(string path, bool sql)
    {
        if (sql)
        {
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (Exception ex)
            {
                SpellStatus = ex.Message + " No lines were listed.";
                return;
            }
            var lines = RacialSpells.SearchSql(text, _spellQuery);
            var hits = lines.Select((line, index) => new SpellHit($"Line {index + 1}", line)).ToList();
            var message = _spellQuery.Trim().Length == 0
                ? "Type a spell name or id. An empty search does not list the file."
                : $"{hits.Count} line(s) in {path} contain \"{_spellQuery.Trim()}\". The SQL file was not changed.";
            ShowSpellHits(message, hits);
            return;
        }
        var table = RacialSpells.ReadTable(path, _spellQuery);
        ShowSpellHits(table.Message, table.Hits);
    }

    private void ShowSpellHits(string message, IReadOnlyList<SpellHit> hits)
    {
        SpellHits.Clear();
        foreach (var hit in hits)
            SpellHits.Add(hit);
        SpellStatus = message;
    }

    private void CopySpell()
    {
        if (_selectedHit is null)
        {
            SpellStatus = "Select a row first. Nothing was copied.";
            return;
        }
        var spell = new RacialSpell
        {
            Source = _selectedHit.Label,
            SpellId = FirstNumber(_selectedHit.Label + " " + _selectedHit.Text),
            RowText = _selectedHit.Text,
            Notes = ""
        };
        _racial.Add(spell);
        RacialList.Add(spell);
        SelectedRacial = spell;
        SpellStatus = "Copied into this project's racial list. Save writes Metadata/racial-spells.json. The client file was not changed.";
        SaveRacial();
    }

    private void RemoveRacial()
    {
        if (_selectedRacial is null)
        {
            SpellStatus = "Select a saved spell to remove. Nothing was removed.";
            return;
        }
        var next = _racial.IndexOf(_selectedRacial);
        _racial.Remove(_selectedRacial);
        var pick = _racial.Count == 0 ? null : _racial[Math.Clamp(next, 0, _racial.Count - 1)];
        SaveRacial();
        SelectedRacial = pick;
        SpellStatus = _session.Projects.DirectoryPath is null
            ? "Removed that spell from the list on screen. It is not saved, because no project is open."
            : "Removed that spell from this project's racial list. The client and server files were not changed.";
    }

    private void SaveRacial()
    {
        if (_selectedRacial is not null)
        {
            _selectedRacial.SpellId = _racialId;
            _selectedRacial.VisualSpellId = _racialVisual;
            _selectedRacial.Notes = _racialNotes;
            _selectedRacial.RowText = _racialRow;
            OnPropertyChanged(nameof(SelectedRacial));
        }
        var directory = _session.Projects.DirectoryPath;
        if (directory is null)
        {
            SpellStatus = "The copy is on screen. It is not saved, because no project is open.";
            return;
        }
        var path = RacialSpells.Save(directory, _racial);
        SpellStatus = $"The racial list is stored in {path}. Visual spell id is your choice for how it looks. The client and server files were not changed.";
        RacialList.Clear();
        foreach (var spell in _racial)
            RacialList.Add(spell);
    }

    private static BoneAdjustment CopyBone(BoneAdjustment bone) => new()
    {
        Index = bone.Index,
        RotationX = bone.RotationX,
        RotationY = bone.RotationY,
        RotationZ = bone.RotationZ,
        TranslationX = bone.TranslationX,
        TranslationY = bone.TranslationY,
        TranslationZ = bone.TranslationZ
    };

    private static string FirstNumber(string text)
    {
        var start = -1;
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsDigit(text[i]))
            {
                if (start < 0)
                    start = i;
            }
            else if (start >= 0)
            {
                return text[start..i];
            }
        }
        return start >= 0 ? text[start..] : "";
    }
}
