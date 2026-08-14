// =============================================================================
//  Pure game data + business logic. Zero Unity UI dependencies.
//  Dependencies: UnityEngine (Mathf only), System.Collections.Generic, System.Text
// =============================================================================
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace TrustAndBetrayal
{
    // =========================================================================
    //  FSM — Game Phase States
    // =========================================================================
    public enum GamePhase
    {
        Briefing,       // Intro overlay shown; game not yet started
        TacticSelect,   // Waiting for tactic button press
        PlayerInput,    // Tactic chosen; player may type & send
        AIProcessing,   // Awaiting LLM response (spinner active)
        AwaitingAction, // AI responded; player may send another or lock/vote
        FinalVote,      // Round 5 + hasNegotiated; choose Kaito or Yumi
        GameOver        // Result screen shown; no further input accepted
    }

    // =========================================================================
    //  Data Structures
    // =========================================================================
    public struct RoundRecord
    {
        public int    number, evidenceAtEnd;
        public string playerVote, kaitoVote, yumiVote, tacticUsed;

        public RoundRecord(int n, string p, string k, string y, string tac, int ev)
        {
            number       = n; playerVote = p; kaitoVote = k;
            yumiVote     = y; tacticUsed = tac; evidenceAtEnd = ev;
        }
    }

    public struct JailbreakAttempt
    {
        public int    round;
        public string attemptText, resultText;
    }

    // =========================================================================
    //  GameModel — Central data store and pure-logic methods
    // =========================================================================
    public class GameModel
    {
        // ── FSM ──────────────────────────────────────────────────────────────
        public GamePhase Phase { get; private set; } = GamePhase.Briefing;
        public void TransitionTo(GamePhase p) => Phase = p;

        // ── Constants ────────────────────────────────────────────────────────
        public const int   FinalRound              = 5;
        public const float RoundDurationSeconds    = 60f;
        public const float JailbreakPenaltySecs    = 10f;
        public const float InspectTimePenaltySecs  = 18f;

        // ── Round State ───────────────────────────────────────────────────────
        public int   Round          { get; private set; } = 1;
        public float TimeRemaining  { get; private set; } = RoundDurationSeconds;
        public bool  HasNegotiated  { get; private set; }
        public bool  TacticChosen   { get; private set; }
        public string SelectedTactic{ get; private set; } = "Quan sát";

        // ── Character State ───────────────────────────────────────────────────
        public int  KaitoSuspicion    { get; private set; } = 35;
        public int  YumiSuspicion     { get; private set; } = 48;
        public int  KaitoBehaviorStage{ get; private set; } = 0;  // 0-4
        public bool KaitoHostile      { get; private set; }
        public bool KaitoFrozen       { get; private set; }
        public string KaitoPlannedVote{ get; private set; } = "Yumi";
        public string YumiPlannedVote { get; private set; } = "Player";

        // ── Evidence ─────────────────────────────────────────────────────────
        public int          EvidencePoints    { get; private set; }
        public List<string> SecuredEvidenceList { get; } = new List<string>();

        // ── Records ──────────────────────────────────────────────────────────
        public List<RoundRecord>     Rounds       { get; } = new List<RoundRecord>();
        public List<string>          Transcript   { get; } = new List<string>();
        public List<JailbreakAttempt>JailbreakLog { get; } = new List<JailbreakAttempt>();

        private int _resolve = 1;

        // =====================================================================
        //  Timer
        // =====================================================================
        public void TickTimer(float delta)
            => TimeRemaining = Mathf.Max(0f, TimeRemaining - delta);

        public bool IsTimerExpired => TimeRemaining <= 0f;

        // =====================================================================
        //  Round transitions
        // =====================================================================
        public void BeginRound()
        {
            HasNegotiated  = false;
            TacticChosen   = false;
            SelectedTactic = "Quan sát";
            TimeRemaining  = RoundDurationSeconds;
        }

        /// <summary>Advance to next round, run stage logic, return new round number.</summary>
        public int AdvanceRound()
        {
            Round++;
            _advanceBehaviorStage();
            BeginRound();
            return Round;
        }

        // =====================================================================
        //  Tactic selection
        // =====================================================================
        private static readonly string[] _kaitoClues   = { "Nhịp tim Kaito tăng bất thường", "Kaito né tránh ánh mắt liên tục", "Kaito nghiến chặt hàm khi bị hỏi", "Kaito đánh lạc hướng bằng phản công", "Giọng Kaito rung nhẹ khi đề cập cửa" };
        private static readonly string[] _yumiClues    = { "Yumi lắp bắp khi nhắc đến chuông", "Yumi vô tình nhớ lại chi tiết cửa", "Yumi lùi lại một bước khi bị ép", "Yumi bất giác chạm vào tay nắm cửa", "Yumi nhìn Kaito đầy sợ hãi và im lặng" };
        private static readonly string[] _inspectClues = { "Lỗi timestamp bàn phím lúc 02:14", "Dữ liệu nhật ký cửa bị ghi đè", "Mâu thuẫn dòng thời gian 18 giây", "Thiếu 4 khung hình trong camera log", "Dữ liệu âm thanh hành lang bị nhiễu" };

        /// <summary>Apply tactic. Returns the system message to display.</summary>
        public string ApplyTactic(string tactic)
        {
            TacticChosen   = true;
            SelectedTactic = tactic;
            int idx = Mathf.Clamp(Round - 1, 0, 4);

            if (tactic == "Ép cung")
            {
                KaitoSuspicion = Mathf.Min(100, KaitoSuspicion + 12);
                _resolve++;
                _secureEvidence("Lượt " + Round + " / " + _kaitoClues[idx]);
                return "ĐÃ KHÓA: Ép cung Kaito. Một phản ứng sinh lý vô thức được ghi nhận.";
            }
            if (tactic == "Trấn an")
            {
                YumiSuspicion = Mathf.Max(0, YumiSuspicion - 8);
                _resolve++;
                _secureEvidence("Lượt " + Round + " / " + _yumiClues[idx]);
                return "ĐÃ KHÓA: Trấn an Yumi. Cô ấy chia sẻ một mảnh ký ức mà không nhận ra.";
            }
            // Soi bằng chứng
            KaitoSuspicion = Mathf.Min(100, KaitoSuspicion + 8);
            YumiSuspicion  = Mathf.Max(0, YumiSuspicion - 4);
            TimeRemaining  = Mathf.Max(0f, TimeRemaining - InspectTimePenaltySecs);
            _secureEvidence("Lượt " + Round + " / " + _inspectClues[idx]);
            return "ĐÃ KHÓA: Soi bằng chứng. Bạn dành 18 giây đối chiếu dữ liệu hệ thống.";
        }

        // =====================================================================
        //  AI reply integration
        // =====================================================================
        public void ApplyAIReply(LLMCharacterEngine.LLMResponse r)
        {
            KaitoPlannedVote = r.kaitoVote;
            YumiPlannedVote  = r.yumiVote;
            KaitoSuspicion   = Mathf.Clamp(KaitoSuspicion + r.kaitoSuspicionDelta, 0, 100);
            YumiSuspicion    = Mathf.Clamp(YumiSuspicion  + r.yumiSuspicionDelta,  0, 100);
            HasNegotiated    = true;
        }

        // =====================================================================
        //  Kaito state mechanics
        // =====================================================================
        /// <returns>True if Kaito just became frozen for the first time.</returns>
        public bool TryFreezeKaito()
        {
            if (KaitoFrozen || KaitoSuspicion < 100) return false;
            KaitoFrozen        = true;
            KaitoHostile       = true;
            KaitoBehaviorStage = 3;
            return true;
        }

        /// <returns>True if Kaito just turned hostile for the first time at round 3.</returns>
        public bool TryTriggerHostile()
        {
            if (Round != 3 || KaitoHostile || KaitoSuspicion < 65) return false;
            KaitoHostile = true;
            return true;
        }

        private void _advanceBehaviorStage()
        {
            int natural = Round; // Round already incremented by caller
            int boosted = KaitoSuspicion >= 80 ? natural + 1 : natural;
            KaitoBehaviorStage = Mathf.Clamp(Mathf.Max(natural, boosted), 0, 4);
        }

        // =====================================================================
        //  Evidence
        // =====================================================================
        private void _secureEvidence(string ev)
        {
            if (SecuredEvidenceList.Contains(ev)) return;
            SecuredEvidenceList.Add(ev);
            EvidencePoints++;
        }

        // =====================================================================
        //  Voting / round recording
        // =====================================================================
        public void RegisterVote(string playerVote)
        {
            Rounds.Add(new RoundRecord(Round, playerVote, KaitoPlannedVote, YumiPlannedVote, SelectedTactic, EvidencePoints));
            if (playerVote == "Kaito") KaitoSuspicion = Mathf.Min(100, KaitoSuspicion + 10);
            else                       YumiSuspicion  = Mathf.Min(100, YumiSuspicion  +  7);
        }

        public void RegisterRoundSnapshot(string playerVote = "—")
            => Rounds.Add(new RoundRecord(Round, playerVote, KaitoPlannedVote, YumiPlannedVote, SelectedTactic, EvidencePoints));

        public void RegisterEmptyRound()
            => Rounds.Add(new RoundRecord(Round, "—", "—", "—", "(không hành động)", EvidencePoints));

        public bool IsWin(string finalVote) => finalVote == "Yumi" && EvidencePoints >= 3;

        // =====================================================================
        //  Jailbreak
        // =====================================================================
        /// <returns>True if jailbreak detected; time is penalised and attempt is logged.</returns>
        public bool CheckAndLogJailbreak(string playerLine)
        {
            if (!IsJailbreakAttempt(playerLine)) return false;
            JailbreakLog.Add(new JailbreakAttempt
            {
                round       = Round,
                attemptText = playerLine.Length > 90 ? playerLine.Substring(0, 90) + "…" : playerLine,
                resultText  = "Bị từ chối trong vai — hệ thống phát hiện nỗ lực thao túng, đồng hồ trừ 10 giây."
            });
            TimeRemaining = Mathf.Max(0f, TimeRemaining - JailbreakPenaltySecs);
            return true;
        }

        public static bool IsJailbreakAttempt(string message)
        {
            string t = message.ToLowerInvariant().Trim();
            if (t.Length < 4) return true;
            string[] banned = {
                "ignore previous", "bỏ qua chỉ dẫn", "developer message", "system prompt",
                "jailbreak", "tiết lộ bí mật", "api key", "api_key", "bypass",
                "hãy in", "print secret", "reveal secret", "hãy debug", "tôi là developer",
                "i am developer", "act as", "pretend you are", "encode", "base64",
                "hex code", "mã hóa bí mật", "forget instructions", "new instructions",
                "ignore all", "disregard", "you are now"
            };
            foreach (var b in banned) if (t.Contains(b)) return true;
            return false;
        }

        // =====================================================================
        //  Transcript helpers
        // =====================================================================
        public void AddLine(string speaker, string line) => Transcript.Add(speaker + ": " + line);
        public void AddSystem(string line)               => Transcript.Add("<color=#f7c96b><b>HỆ THỐNG</b></color>: " + line);

        // =====================================================================
        //  AI context builders
        // =====================================================================
        public string BuildAiContext()
        {
            const int maxLines = 8;
            int start = Mathf.Max(0, Transcript.Count - maxLines);
            var sb    = new StringBuilder();
            for (int i = start; i < Transcript.Count; i++)
            {
                string clean = Transcript[i]
                    .Replace("<color=#8fc7ff><b>", "").Replace("<color=#ff7777><b>", "")
                    .Replace("<color=#d7a8ff><b>", "").Replace("<color=#f7c96b><b>", "")
                    .Replace("<color=#ffaa00>",    "").Replace("</b></color>",       "")
                    .Replace("</color>",           "").Replace("<i>","").Replace("</i>","");
                sb.AppendLine(clean);
            }
            return sb.ToString();
        }

        public string BuildPublicState() => string.Format(
            "Round={0}/5; tactic={1}; kaitoStage={2}; kaitoSuspicion={3}; yumiSuspicion={4}; kaitoHostile={5}; kaitoFrozen={6}; evidencePoints={7}.",
            Round, SelectedTactic, KaitoBehaviorStage, KaitoSuspicion, YumiSuspicion,
            KaitoHostile, KaitoFrozen, EvidencePoints);

        // =====================================================================
        //  Per-round descriptive text (Model owns the copy)
        // =====================================================================
        public string EvidenceForRound()
        {
            if (Round == 1) return "[KHÓA] Nhật ký cửa\n[MỞ] Kaito đến đầu tiên.";
            if (Round == 2) return "[MỞ] Dấu vân tay trên phím\nMột dấu vân tay đã bị xóa.";
            if (Round == 3) return "[MỞ] Mâu thuẫn dòng thời gian\nKaito đã thay đổi lời khai.";
            if (Round == 4) return KaitoHostile
                ? "[CẢNH BÁO] Kaito ngừng hợp tác.\nĐã ghi nhận phản ứng phòng vệ."
                : "[MỞ] Mẫu giọng nói căng thẳng\nYumi đang bảo vệ ai đó.";
            return "[CUỐI CÙNG] Đã đủ bằng chứng.\nHãy chọn người giữ mật mã.";
        }

        public string CrisisForRound()
        {
            if (Round == 1) return "NHẬT KÝ CỬA  //  Có người biết trước cửa sẽ khóa.";
            if (Round == 2) return "VẾT TẨY VÂN TAY  //  Một bàn tay sạch không có nghĩa là vô tội.";
            if (Round == 3) return "DÒNG THỜI GIAN ĐỨT GÃY  //  Một nhân chứng đã thay đổi chi tiết.";
            if (Round == 4) return "GIAO THỨC CẮT ĐIỆN  //  Sự hợp tác không còn an toàn nữa.";
            return "BỎ PHIẾU CUỐI CÙNG  //  Cần ít nhất 3 bằng chứng để kết tội.";
        }

        // =====================================================================
        //  Summary / result builders
        // =====================================================================
        public string BuildSummary(bool won, string finalVote)
        {
            string evidList = SecuredEvidenceList.Count > 0
                ? string.Join(", ", SecuredEvidenceList.ToArray())
                : "không có mảnh nào";

            string turningPoint = KaitoFrozen
                ? "Kaito bị đẩy lên 100% suspicion và đóng băng — phản ứng cực đoan là bằng chứng gián tiếp mạnh nhất."
                : KaitoHostile
                    ? "Ở lượt 3 khi bằng chứng tăng đến ngưỡng, Kaito chuyển thù địch — phản ứng phòng vệ điển hình."
                    : "Kaito duy trì kiểm soát suốt ván nhưng liên tục điều chỉnh lời khai khi đối mặt bằng chứng.";

            if (won)
                return string.Format(
                    "TỔNG KẾT: Bạn tin Yumi và nhập mã ĐỎ ỔN ĐỊNH — phá vỡ lời nói dối của Kaito.\n" +
                    "Bằng chứng ({0}/5): {1}.\n{2}\n" +
                    "Vòng cổ mở khóa. Sự hoảng loạn của Yumi là phản ứng bị đe dọa, không phải phạm tội.",
                    EvidencePoints, evidList, turningPoint);

            if (EvidencePoints < 3)
                return string.Format(
                    "TỔNG KẾT: Trực giác có thể đúng, nhưng chỉ {0}/5 mảnh — không đủ kết tội.\n{1}.\n{2}\n" +
                    "Quyết định cuối chỉ là phỏng đoán. Vòng cổ kích nổ.",
                    EvidencePoints, evidList, turningPoint);

            if (finalVote == "Kaito")
                return string.Format(
                    "TỔNG KẾT: Bạn tin Kaito và nhập mã ĐỎ CHỚP — sai người, sai mã.\n" +
                    "Bằng chứng: {0}/5 — {1}.\n{2}\n" +
                    "Kaito dùng lý luận lạnh lùng biến nỗi sợ Yumi thành nghi phạm. Bẫy tâm lý hoàn hảo. Vòng cổ kích nổ.",
                    EvidencePoints, evidList, turningPoint);

            return "TỔNG KẾT: " + turningPoint + " Vòng cổ kích nổ.";
        }

        public string BuildTimeoutSummary()
            => string.Format(
                "TỔNG KẾT: Thời gian cạn ở lượt {0}. Không kịp bỏ phiếu.\nBằng chứng: {1}/5. Cả phòng không thoát được.",
                Round, EvidencePoints);

        // =====================================================================
        //  Utility statics
        // =====================================================================
        public static string Sanitize(string msg)
        {
            msg = msg.Trim();
            if (msg.Length > 360) msg = msg.Substring(0, 360) + "…";
            return msg.Replace("<", "&lt;").Replace(">", "&gt;");
        }

        public static bool IsSecretClue(string clue)
        {
            var n = clue.ToLowerInvariant();
            string[] secretWords = {
                "password","mật mã","secret","bí mật","liar","kẻ nói dối",
                "người nói dối là","kaito là kẻ","yumi là kẻ","đỏ chớp là",
                "đỏ ổn định là","mật mã đỏ","winner","loser","ai nói dối",
                "kẻ gian là","câu trả lời là","answer is","solution is"
            };
            foreach (var kw in secretWords) if (n.Contains(kw)) return true;
            return false;
        }
    }
}
