// =============================================================================
//  Owns the Finite State Machine. Wires GameModel ↔ UIManager ↔ LLMCharacterEngine.
//  Single source of truth for phase transitions.
// =============================================================================
using System.Collections;
using UnityEngine;

namespace TrustAndBetrayal
{
    public sealed class GameController : MonoBehaviour
    {
        // ── MVC references ────────────────────────────────────────────────────
        private GameModel  _model;
        private UIManager  _ui;

        // ── Bootstrap ─────────────────────────────────────────────────────────
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindFirstObjectByType<GameController>() != null) return;
            var go = new GameObject("CHOT DON");
            go.AddComponent<UIManager>();
            go.AddComponent<GameController>();
        }

        // =====================================================================
        //  Lifecycle
        // =====================================================================
        private void Awake()
        {
            _model = new GameModel();
            _ui    = GetComponent<UIManager>();

            // Wire UI events → Controller handlers
            _ui.OnTacticSelected  += _onTacticSelected;
            _ui.OnPlayerSend      += _onPlayerSend;
            _ui.OnContinuePressed += _onContinuePressed;
            _ui.OnVotePressed     += _onVotePressed;
            _ui.OnJailbreakToggle += _onJailbreakToggle;

            // Build the visual interface
            _ui.BuildInterface();

            // Seed opening transcript
            _model.AddSystem("GIAO THỨC CHỐT ĐƠN  //  NIỀM TIN & SỰ PHẢN BỘI");
            _model.AddSystem("Luật công khai: Ba người đeo vòng cổ kích nổ. Kaito nói ĐỎ CHỚP, Yumi nói ĐỎ ỔN ĐỊNH. Một người nói dối. Bạn nhập sai mã, bom kích hoạt.");
            _model.AddSystem("Mục tiêu: 4 lượt điều tra, 1 lượt bỏ phiếu. Cần ≥ 3 mảnh bằng chứng để kết tội hợp lệ.");
            _model.AddSystem("THẺ KHỦNG HOẢNG  //  " + _model.CrisisForRound());

            _ui.Refresh(_model, _model.Phase);
            _ui.ShowBriefing(_enterGame);
        }

        private void Update()
        {
            if (_model.Phase == GamePhase.Briefing || _model.Phase == GamePhase.GameOver) return;

            _model.TickTimer(Time.deltaTime);
            _ui.RefreshHudOnly(_model);

            if (_model.IsTimerExpired)
                _handleTimeout();
        }

        // =====================================================================
        //  FSM — Enter Game
        // =====================================================================
        private void _enterGame()
        {
            _transitionTo(GamePhase.TacticSelect);
            _ui.Refresh(_model, _model.Phase);   // update status + enable tactic buttons
        }

        // =====================================================================
        //  FSM — Tactic selected
        // =====================================================================
        private void _onTacticSelected(string tactic)
        {
            if (_model.Phase != GamePhase.TacticSelect) return;
            if (tactic == "Ép cung" && _model.KaitoFrozen)
            {
                _model.AddSystem("ÉP CUNG đã bị vô hiệu hóa — Kaito đóng băng hoàn toàn.");
                _ui.Refresh(_model, _model.Phase);
                return;
            }

            string systemMsg = _model.ApplyTactic(tactic);
            _model.AddSystem(systemMsg);

            // Freeze check
            if (_model.TryFreezeKaito())
                _model.AddSystem("KHÓA: Suspicion Kaito đạt 100%. Kaito đóng băng. ÉP CUNG bị vô hiệu vĩnh viễn.");

            _transitionTo(GamePhase.PlayerInput);
            _ui.Refresh(_model, _model.Phase);   // enable input field & send button
        }

        // =====================================================================
        //  FSM — Player sends message
        // =====================================================================
        private void _onPlayerSend(string rawText)
        {
            if (_model.Phase != GamePhase.PlayerInput && _model.Phase != GamePhase.AwaitingAction) return;
            if (_model.IsTimerExpired || string.IsNullOrWhiteSpace(rawText)) return;

            string playerLine = GameModel.Sanitize(rawText);

            // Jailbreak detection
            if (_model.CheckAndLogJailbreak(playerLine))
                _model.AddSystem("<color=#ffaa00>[CẢNH BÁO GIAO THỨC]</color> Vi phạm giao thức phòng giam. Đồng hồ bị trừ 10 giây.");

            _model.AddSystem("HÀNH ĐỘNG: " + _model.SelectedTactic + ". Căn phòng nín thở.");
            _model.AddLine("<color=#8fc7ff><b>BẠN</b></color>", playerLine);

            _transitionTo(GamePhase.AIProcessing);
            StartCoroutine(_aiProcessingRoutine(playerLine));
        }

        // =====================================================================
        //  FSM — AI Processing (spinner active here)
        // =====================================================================
        private IEnumerator _aiProcessingRoutine(string playerLine)
        {
            _ui.StartSpinner();
            _ui.Refresh(_model, _model.Phase);

            string tacticalMsg = "[Tactic: " + _model.SelectedTactic + "] " + playerLine;
            LLMCharacterEngine.LLMResponse reply = null;

            yield return StartCoroutine(LLMCharacterEngine.RequestReply(
                tacticalMsg,
                _model.KaitoHostile,
                _model.KaitoBehaviorStage,
                _model.Round,
                _model.BuildPublicState(),
                _model.BuildAiContext(),
                r => reply = r));

            // Apply reply to model
            _model.ApplyAIReply(reply);

            _model.AddLine("<color=#ff7777><b>KAITO</b></color>", reply.kaitoLine);
            _model.AddLine("<color=#d7a8ff><b>YUMI</b></color>",  reply.yumiLine);

            // Filter and add public clues
            if (!string.IsNullOrWhiteSpace(reply.kaitoClue) && !GameModel.IsSecretClue(reply.kaitoClue))
                _model.AddSystem("QUAN SÁT: " + GameModel.Sanitize(reply.kaitoClue));
            if (!string.IsNullOrWhiteSpace(reply.yumiClue)  && !GameModel.IsSecretClue(reply.yumiClue))
                _model.AddSystem("QUAN SÁT: " + GameModel.Sanitize(reply.yumiClue));

            _model.AddSystem(reply.isFallback
                ? "<color=#ffaa00>[OFFLINE]</color> Mạng AI quá tải. Mô phỏng nội bộ kích hoạt."
                : "AI LINK: Phản hồi sống từ Gemini nhận được.");

            // Freeze / hostile checks after reply
            if (_model.TryFreezeKaito())
                _model.AddSystem("KHÓA: Kaito đóng băng hoàn toàn — suspicion 100%.");
            if (_model.TryTriggerHostile())
                _model.AddLine("<color=#ff7777><b>KAITO</b></color>",
                    "Cậu đã biến điều tra thành phiên tòa. Từ giờ tôi không nợ cậu lời giải thích nào nữa.");

            _ui.StopSpinner();

            // Determine next state
            if (_model.Round == GameModel.FinalRound)
                _transitionTo(GamePhase.FinalVote);
            else
                _transitionTo(GamePhase.AwaitingAction);

            _model.AddSystem(_model.Round < GameModel.FinalRound
                ? "Bạn vẫn còn thời gian đối chất thêm, hoặc khóa hồ sơ để sang lượt."
                : "Lượt cuối: tiếp tục đối chất hoặc chọn người bạn tin.");

            _ui.Refresh(_model, _model.Phase);
        }

        // =====================================================================
        //  FSM — Continue (lock & next round)
        // =====================================================================
        private void _onContinuePressed()
        {
            if (_model.Phase != GamePhase.AwaitingAction) return;
            if (_model.Round >= GameModel.FinalRound) return;

            _model.RegisterRoundSnapshot();

            int newRound = _model.AdvanceRound(); // increments round, resets flags
            _model.AddSystem("Lượt " + newRound + " bắt đầu.  Đồng hồ 60 giây khởi động lại.");
            _model.AddSystem("THẺ KHỦNG HOẢNG  //  " + _model.CrisisForRound());

            _transitionTo(GamePhase.TacticSelect);
            _ui.Refresh(_model, _model.Phase);   // reset UI for new round
        }

        // =====================================================================
        //  FSM — Final Vote
        // =====================================================================
        private void _onVotePressed(string playerVote)
        {
            if (_model.Phase != GamePhase.FinalVote) return;

            _model.RegisterVote(playerVote);
            _model.AddSystem(string.Format("BỎ PHIẾU CUỐI: Bạn → {0}  |  Kaito → {1}  |  Yumi → {2}",
                playerVote, _model.KaitoPlannedVote, _model.YumiPlannedVote));

            _finish(playerVote);
        }

        // =====================================================================
        //  FSM — Timeout handler
        // =====================================================================
        private void _handleTimeout()
        {
            if (_model.Phase == GamePhase.GameOver || _model.Phase == GamePhase.Briefing) return;

            // Only trigger once (guard: transition to GameOver immediately on FinalRound timeout)
            if (_model.Round == GameModel.FinalRound)
            {
                _model.AddSystem("THỜI GIAN HẾT: Vòng cổ từ chối mọi mã chưa xác nhận. Bom kích hoạt.");
                _model.RegisterRoundSnapshot("Timeout");
                _finish("Timeout");
                return;
            }

            // Mid-game timeout — advance round automatically
            if (_model.HasNegotiated)
                _model.RegisterRoundSnapshot();
            else
                _model.RegisterEmptyRound();

            _model.AddSystem(!_model.HasNegotiated
                ? "THỜI GIAN HẾT: Không có hành động nào được thực hiện trong lượt này."
                : "THỜI GIAN HẾT: Hồ sơ lượt " + _model.Round + " bị niêm phong tự động.");

            int newRound = _model.AdvanceRound();
            _model.AddSystem("Lượt " + newRound + " bắt đầu.  Đồng hồ khởi động lại.");
            _model.AddSystem("THẺ KHỦNG HOẢNG  //  " + _model.CrisisForRound());

            _transitionTo(GamePhase.TacticSelect);
            _ui.Refresh(_model, _model.Phase);
        }

        // =====================================================================
        //  FSM — Game Over
        // =====================================================================
        private void _finish(string finalVote)
        {
            _ui.StopSpinner();
            _transitionTo(GamePhase.GameOver);

            bool isTimeout = finalVote == "Timeout";
            bool won       = !isTimeout && _model.IsWin(finalVote);

            string summary = isTimeout ? _model.BuildTimeoutSummary() : _model.BuildSummary(won, finalVote);
            _model.AddSystem(summary);

            string headline = won       ? "<b><color=#79f5b4>BẠN ĐÃ SỐNG SÓT</color></b>"
                            : isTimeout ? "<b><color=#ff6472>THỜI GIAN CẠN — BOM KÍCH NỔ</color></b>"
                                        : "<b><color=#ff6472>BOM ĐÃ KÍCH NỔ</color></b>";

            string body = UIManager.BuildResultBody(_model, summary);
            _ui.ShowResult(_model, headline, body);
            _ui.Refresh(_model, _model.Phase);
        }

        // =====================================================================
        //  Jailbreak report
        // =====================================================================
        private void _onJailbreakToggle()
        {
            _ui.RefreshAndShowJailbreakPanel(_model);
        }

        // =====================================================================
        //  FSM transition helper
        // =====================================================================
        private void _transitionTo(GamePhase newPhase)
        {
            _model.TransitionTo(newPhase);
            // Additional entry actions per state
            switch (newPhase)
            {
                case GamePhase.TacticSelect:
                    // Make sure buttons are enabled at entry
                    break;
                case GamePhase.AIProcessing:
                    // Spinner started in coroutine; buttons locked in Refresh
                    break;
                case GamePhase.GameOver:
                    // Handled by ShowResult
                    break;
            }
        }
    }
}
