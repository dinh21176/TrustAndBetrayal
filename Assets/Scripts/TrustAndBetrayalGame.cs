// =============================================================================

//
//  The monolithic Object has been split into:
//    • GameModel.cs        — Pure data + business logic (no Unity UI)
//    • UIManager.cs        — View: all UI construction + rendering + spinner
//    • GameController.cs   — Controller: FSM, event wiring, orchestration
//    • LLMCharacterEngine.cs — Standalone AI/API engine
//
//  Bootstrap entry point → GameController.Bootstrap()
//  [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
// =============================================================================
