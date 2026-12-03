using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SyncSentry.Editor.UI
{
    public enum SyncSentryLanguage
    {
        En = 0,
        Es = 1,
        Ja = 2,
        Fr = 3,
        Ko = 4,
        Zh = 5
    }

    public static class SyncSentryLoc
    {
        private const string PrefKey = "SyncSentry_Language";

        public static readonly string[] LanguageLabels =
        {
            "EN · English",
            "ES · Español",
            "JA · 日本語",
            "FR · Français",
            "KO · 한국어",
            "ZH · 中文"
        };

        public static readonly string[] CompactLanguageLabels =
        {
            "EN",
            "ES",
            "JA",
            "FR",
            "KO",
            "ZH"
        };

        // Order in each array: En, Es, Ja, Fr, Ko, Zh
        private static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["header.subtitle"] = new[]
            {
                "Roslyn AST network analyzer, in-world monitor & safe UdonSharp templates",
                "Analizador AST de red, monitor in-world y plantillas seguras para UdonSharp",
                "Roslyn AST ネットワーク解析・ワールド内モニター・UdonSharp 安全テンプレート",
                "Analyseur AST réseau, moniteur en monde et modèles sûrs pour UdonSharp",
                "Roslyn AST 네트워크 분석기, 인월드 모니터 및 UdonSharp 안전 템플릿",
                "Roslyn AST 网络分析器、世界内监视器与 UdonSharp 安全模板"
            },
            ["header.subtitleShort"] = new[]
            {
                "AST network analyzer & monitor for UdonSharp",
                "Analizador AST, monitor y plantillas UdonSharp",
                "UdonSharp 用 AST 解析＆同期モニター",
                "Analyseur AST et moniteur UdonSharp",
                "UdonSharp AST 분석 및 동기화 모니터",
                "UdonSharp AST 网络分析与监视器"
            },
            ["health.ok"] = new[] { "HEALTHY", "SALUDABLE", "正常", "SAIN", "정상", "健康" },
            ["health.warn"] = new[] { "ATTENTION", "ATENCIÓN", "注意", "ATTENTION", "주의", "注意" },
            ["health.crit"] = new[] { "CRITICAL", "CRÍTICO", "重大", "CRITIQUE", "심각", "严重" },
            ["btn.scan"] = new[] { "Scan", "Analizar", "解析", "Analyser", "분석", "扫描" },
            ["btn.fixSafe"] = new[] { "Fix Safe ({0})", "Arreglar seguros ({0})", "安全修正 ({0})", "Corriger sûrs ({0})", "안전 수정 ({0})", "安全修复 ({0})" },
            ["btn.fixSafeShort"] = new[] { "Safe ({0})", "Seguros ({0})", "修正 ({0})", "Sûrs ({0})", "안전 ({0})", "修复 ({0})" },
            ["btn.json"] = new[] { "JSON", "JSON", "JSON", "JSON", "JSON", "JSON" },
            ["btn.md"] = new[] { "MD", "MD", "MD", "MD", "MD", "MD" },

            ["kpi.scripts"] = new[] { "U# Scripts", "Scripts U#", "U# スクリプト", "Scripts U#", "U# 스크립트", "U# 脚本" },
            ["kpi.scriptsSub"] = new[] { "Scanned in Assets/", "Escaneados en Assets/", "Assets/ をスキャン", "Analysés dans Assets/", "Assets/ 스캔됨", "已在 Assets/ 扫描" },
            ["kpi.findings"] = new[] { "Findings", "Hallazgos", "検出数", "Alertes", "감지 항목", "发现问题" },
            ["kpi.safeFixes"] = new[] { "Safe Fixes", "Fixes Seguros", "安全修正", "Correctifs sûrs", "안전 수정", "安全修复" },
            ["kpi.safeFixesSub"] = new[] { "Appr:{0} · Man:{1}", "Aprob:{0} · Man:{1}", "承認:{0} · 手動:{1}", "Appr:{0} · Man:{1}", "승인:{0} · 수동:{1}", "审批:{0} · 手动:{1}" },
            ["kpi.scene"] = new[] { "Active Scene", "Escena Activa", "現在のシーン", "Scène active", "현재 씬", "当前场景" },
            ["kpi.sceneSub"] = new[] { "M:{0} C:{1} · Mon:{2}", "M:{0} C:{1} · Mon:{2}", "M:{0} C:{1} · 監視:{2}", "M:{0} C:{1} · Mon:{2}", "M:{0} C:{1} · 모니:{2}", "M:{0} C:{1} · 监视:{2}" },
            ["yes"] = new[] { "Yes", "Sí", "あり", "Oui", "있음", "有" },
            ["no"] = new[] { "No", "No", "なし", "Non", "없음", "无" },

            ["tab.analysis"] = new[] { "Analysis ({0})", "Análisis ({0})", "解析 ({0})", "Analyse ({0})", "분석 ({0})", "分析 ({0})" },
            ["tab.scene"] = new[] { "Scene ({0})", "Escena ({0})", "シーン ({0})", "Scène ({0})", "씬 ({0})", "场景 ({0})" },
            ["tab.toolkit"] = new[] { "Prefabs & Guides", "Prefabs y Guías", "Prefab＆ガイド", "Prefabs & Guides", "프리팹 및 가이드", "预制件与指南" },
            ["tab.toolkitShort"] = new[] { "Prefabs", "Prefabs", "Prefab", "Prefabs", "프리팹", "预制件" },
            ["tab.backups"] = new[] { "Backups ({0})", "Respaldos ({0})", "復元 ({0})", "Sauveg. ({0})", "백업 ({0})", "备份 ({0})" },

            ["filter.severity"] = new[] { "Severity:", "Severidad:", "重要度:", "Gravité :", "심각도:", "严重性:" },
            ["filter.all"] = new[] { "All", "Todas", "すべて", "Toutes", "전체", "全部" },
            ["filter.search"] = new[] { "Search:", "Buscar:", "検索:", "Chercher :", "검색:", "搜索:" },

            ["safety.safe"] = new[] { "Safe", "Seguro", "安全", "Sûr", "안전", "安全" },
            ["safety.approval"] = new[] { "Approval", "Aprobación", "要承認", "Approbation", "승인 필요", "需审批" },
            ["safety.manual"] = new[] { "Manual", "Manual", "手動", "Manuel", "수동", "手动" },

            ["btn.diff"] = new[] { "View diff", "Ver diff", "差分表示", "Voir diff", "차이 보기", "查看差异" },
            ["btn.diffShort"] = new[] { "Diff", "Diff", "差分", "Diff", "차이", "差异" },
            ["btn.fix"] = new[] { "Fix", "Arreglar", "修正", "Corriger", "수정", "修复" },
            ["label.reason"] = new[] { "Reason:", "Motivo:", "理由:", "Motif :", "사유:", "原因:" },
            ["label.fix"] = new[] { "Fix:", "Arreglo:", "修正案:", "Correctif :", "해결:", "建议:" },

            ["empty.cleanTitle"] = new[]
            {
                "All clean: 0 sync issues detected",
                "Todo limpio: 0 problemas de sincronización detectados",
                "問題なし：同期エラーは検出されませんでした",
                "Tout est propre : 0 problème de synchro détecté",
                "깔끔함: 동기화 문제가 감지되지 않았습니다",
                "一切正常：未检测到同步问题"
            },
            ["empty.cleanBody"] = new[]
            {
                "Scanned {0} script(s) in Assets/. Inspect your active scene or instantiate templates from Prefabs & Guides.",
                "Se escanearon {0} script(s) en Assets/. Revisa tu escena activa o instancia plantillas desde Prefabs.",
                "Assets/ 内の {0} 個のスクリプトを解析しました。シーン確認やテンプレート配置ができます。",
                "{0} script(s) analysé(s) dans Assets/. Inspectez la scène active ou ajoutez un modèle.",
                "Assets/의 {0}개 스크립트를 스캔했습니다. 현재 씬을 확인하거나 템플릿을 배치하세요.",
                "已扫描 Assets/ 中的 {0} 个脚本。请检查当前场景或在预制件页签中实例化模板。"
            },
            ["empty.filterTitle"] = new[]
            {
                "No findings match the current filters",
                "Ningún hallazgo coincide con los filtros actuales",
                "現在のフィルターに一致する検出はありません",
                "Aucune alerte ne correspond aux filtres actuels",
                "현재 필터와 일치하는 항목이 없습니다",
                "没有符合当前筛选条件的结果"
            },
            ["empty.filterBody"] = new[]
            {
                "Enable more rules or clear the search box to view all findings.",
                "Activa más reglas o limpia el campo de búsqueda para ver todos los resultados.",
                "ルールを有効にするか検索欄をクリアしてください。",
                "Activez plus de règles ou videz la recherche pour tout afficher.",
                "규칙을 켜거나 검색어를 지워 전체 결과를 보세요.",
                "请启用更多规则或清空搜索框以查看全部结果。"
            },
            ["btn.viewScene"] = new[] { "View Active Scene", "Ver Escena Activa", "シーンを見る", "Voir scène active", "현재 씬 보기", "查看当前场景" },
            ["btn.openToolkit"] = new[] { "Prefabs & Guides", "Prefabs y Guías", "Prefab＆ガイド", "Prefabs & Guides", "프리팹 및 가이드", "预制件与指南" },

            ["scene.untitled"] = new[] { "Unsaved scene", "Sin escena guardada", "未保存シーン", "Scène non enregistrée", "저장 안 된 씬", "未保存场景" },
            ["scene.monitorActive"] = new[] { "MONITOR ACTIVE", "MONITOR ACTIVO", "監視有効", "MONITEUR ACTIF", "모니터 활성", "监视器已启用" },
            ["scene.noMonitor"] = new[] { "NO MONITOR", "SIN MONITOR", "監視なし", "SANS MONITEUR", "모니터 없음", "无监视器" },
            ["scene.rescan"] = new[] { "Rescan", "Reescanear", "再スキャン", "Réanalyser", "다시 스캔", "重新扫描" },
            ["scene.selectMonitor"] = new[] { "Ping Monitor", "Ir al Monitor", "モニター選択", "Voir moniteur", "모니터 선택", "定位监视器" },
            ["scene.addMonitor"] = new[] { "+ Add Monitor", "+ Añadir Monitor", "+ モニター追加", "+ Ajouter moniteur", "+ 모니터 추가", "+ 添加监视器" },
            ["scene.emptyTitle"] = new[]
            {
                "No UdonBehaviour components in the active scene.",
                "No hay componentes UdonBehaviour en la escena activa.",
                "現在のシーンに UdonBehaviour がありません。",
                "Aucun composant UdonBehaviour dans la scène active.",
                "현재 씬에 UdonBehaviour 컴포넌트가 없습니다.",
                "当前场景中没有 UdonBehaviour 组件。"
            },
            ["scene.emptyBody"] = new[]
            {
                "Instantiate SyncSentryMonitor or any of the 4 templates from Prefabs & Guides.",
                "Instancia SyncSentryMonitor o cualquiera de las 4 plantillas desde Prefabs y Guías.",
                "Prefab＆ガイドから SyncSentryMonitor や 4 つのテンプレートを配置できます。",
                "Instanciez SyncSentryMonitor ou l'un des 4 modèles depuis Prefabs & Guides.",
                "프리팹 및 가이드에서 SyncSentryMonitor 또는 4개 템플릿을 배치하세요.",
                "可从“预制件与指南”实例化 SyncSentryMonitor 或 4 个模板。"
            },
            ["scene.noProgram"] = new[] { "Missing programSource", "Sin programSource", "programSource なし", "programSource manquant", "programSource 없음", "缺少 programSource" },
            ["scene.noProgramBadge"] = new[] { "NO PROGRAM", "SIN PROGRAM", "プログラム無", "SANS PROG.", "프로그램 없음", "无程序" },
            ["scene.monitorBadge"] = new[] { "MONITOR", "MONITOR", "モニター", "MONITEUR", "모니터", "监视器" },
            ["scene.deleted"] = new[] { "(Deleted)", "(Eliminado)", "(削除済み)", "(Supprimé)", "(삭제됨)", "(已删除)" },
            ["scene.script"] = new[] { "Script: {0}", "Script: {0}", "スクリプト: {0}", "Script : {0}", "스크립트: {0}", "脚本: {0}" },
            ["scene.syncedVars"] = new[] { "{0} synced", "{0} synced", "{0} 変数", "{0} synchro", "{0} 동기화", "{0} 同步变量" },
            ["scene.alertsBtn"] = new[] { "{0} alert(s)", "{0} alerta(s)", "{0} 件の警告", "{0} alerte(s)", "경고 {0}건", "{0} 个警告" },
            ["scene.ok"] = new[] { "OK", "OK", "OK", "OK", "OK", "正常" },
            ["scene.fixModeBtn"] = new[] { "Fix Mode", "Corregir modo", "モード修正", "Corriger mode", "모드 수정", "修复模式" },
            ["scene.mismatchNote"] = new[]
            {
                "Code: {0} != Scene: {1}",
                "Código: {0} != Escena: {1}",
                "コード: {0} != シーン: {1}",
                "Code : {0} != Scène : {1}",
                "코드: {0} != 씬: {1}",
                "代码: {0} != 场景: {1}"
            },
            ["scene.budgetWarn"] = new[] { "Heavy", "Pesado", "注意", "Lourd", "주의", "偏大" },
            ["scene.budgetOver"] = new[] { "OVER", "EXCESO", "超過", "DÉPASSÉ", "초과", "超限" },

            ["toolkit.header"] = new[]
            {
                "In-world Monitor & Synced Templates (PC & Quest)",
                "Monitor in-world y Plantillas Sincronizadas (PC & Quest)",
                "ワールド内モニター＆同期テンプレート (PC & Quest 対応)",
                "Moniteur en monde et Modèles synchronisés (PC & Quest)",
                "인월드 모니터 및 동기화 템플릿 (PC & Quest 지원)",
                "世界内监视器与同步模板 (支持 PC 与 Quest)"
            },
            ["toolkit.monitorDesc"] = new[]
            {
                "In-world panel: current owner, last sync, bytes, failures, IsClogged & rx latency.",
                "Panel en mundo: dueño actual, última sync, bytes, fallos, IsClogged y latencia.",
                "現在の Owner・最終同期・送信バイト・失敗数・IsClogged・遅延を表示。",
                "Panneau en monde : propriétaire, dernière synchro, octets, échecs, IsClogged et latence.",
                "현재 소유자, 마지막 동기화, 전송 바이트, 실패, IsClogged, 지연 시간 표시.",
                "世界内面板：当前所有者、上次同步、字节数、失败数、IsClogged 与延迟。"
            },
            ["toolkit.buttonDesc"] = new[]
            {
                "Synced ON/OFF toggle button with press counter and world-space text.",
                "Botón ON/OFF sincronizado con contador de pulsaciones y texto en mundo.",
                "押下回数カウンターと表示テキスト付きの同期 ON/OFF ボタン。",
                "Bouton ON/OFF synchronisé avec compteur d'appuis et texte en monde.",
                "누른 횟수 카운터와 월드 텍스트가 포함된 동기화 ON/OFF 버튼.",
                "带按压计数与世界文本的同步开关按钮。"
            },
            ["toolkit.doorDesc"] = new[]
            {
                "Smooth hinged door with collider toggle and instant snap for late joiners.",
                "Puerta suavizada con toggle de collider y snap instantáneo para late joiners.",
                "滑らかな開閉・コライダー切替・途中参加時の即時反映に対応したドア。",
                "Porte animée avec bascule de collider et alignement immédiat pour nouveaux arrivants.",
                "부드러운 개폐, 콜라이더 토글, 늦은 참가자 즉시 반영을 지원하는 문.",
                "支持平滑旋转、碰撞体切换与后进玩家瞬时同步的门。"
            },
            ["toolkit.scoreboardDesc"] = new[]
            {
                "Team A / Team B synced scoreboard displaying the latest scorer.",
                "Marcador sincronizado Equipo A / Equipo B mostrando último anotador.",
                "Team A / Team B のスコアと最終得点者を同期表示するボード。",
                "Tableau des scores Équipe A / Équipe B affichant le dernier marqueur.",
                "팀 A / 팀 B 점수 및 마지막 득점자를 동기화 표시하는 점수판.",
                "显示 A 队 / B 队分数及最后得分者的同步记分板。"
            },
            ["toolkit.turnDesc"] = new[]
            {
                "Turn tracker with automatic OnPlayerLeft handling to avoid stuck turns.",
                "Control de turnos con manejo automático de OnPlayerLeft sin bloqueos.",
                "OnPlayerLeft 対応により担当プレイヤー退出時も進行が止まらないターン管理。",
                "Gestionnaire de tours gérant OnPlayerLeft pour éviter les blocages.",
                "OnPlayerLeft 자동 처리로 턴 소유자 퇴장 시에도 멈추지 않는 턴 시스템.",
                "自动处理 OnPlayerLeft 以防玩家离开卡死的回合系统。"
            },
            ["toolkit.demoTitle"] = new[] { "Example Scene & Guides", "Escena Demo y Pruebas", "デモシーン＆テスト", "Scène démo & Guides", "예제 씬 및 테스트", "示例场景与测试" },
            ["toolkit.demoBadge"] = new[] { "Sample", "Sample", "サンプル", "Exemple", "샘플", "示例" },
            ["toolkit.demoDesc"] = new[]
            {
                "Rebuild Samples~/ExampleWorld/ExampleWorld.unity or open the multiplayer guide.",
                "Regenera Samples~/ExampleWorld/ExampleWorld.unity o abre la guía multijugador.",
                "ExampleWorld.unity の再生成またはマルチプレイ検証ガイドを開きます。",
                "Régénérer Samples~/ExampleWorld/ExampleWorld.unity ou ouvrir le guide multijoueur.",
                "ExampleWorld.unity를 다시 생성하거나 멀티플레이어 테스트 가이드를 엽니다.",
                "重新生成 Samples~/ExampleWorld/ExampleWorld.unity 或打开多人测试指南。"
            },
            ["toolkit.instantiate"] = new[] { "+ Instantiate", "+ Instanciar", "+ 配置", "+ Instancier", "+ 배치", "+ 实例化" },
            ["toolkit.viewPrefab"] = new[] { "View Prefab", "Ver prefab", "Prefab選択", "Voir prefab", "프리팹 보기", "查看预制件" },
            ["toolkit.openGuide"] = new[] { "TestingGuide.md", "TestingGuide.md", "テストガイド", "TestingGuide.md", "테스트 가이드", "测试指南" },
            ["toolkit.rebuildSample"] = new[] { "Rebuild Sample", "Rebuild Sample", "再ビルド", "Reconstruire", "샘플 재생성", "重建示例" },
            ["toolkit.generatedNotif"] = new[] { "Generated: {0}", "Generado: {0}", "生成完了: {0}", "Généré : {0}", "생성됨: {0}", "已生成: {0}" },
            ["toolkit.checklistTitle"] = new[]
            {
                "Multiplayer Checklist (VRChat Build & Test)",
                "Checklist Multijugador (Build & Test)",
                "マルチプレイ確認リスト (Build & Test)",
                "Liste multijoueur (VRChat Build & Test)",
                "멀티플레이어 체크리스트 (Build & Test)",
                "多人联机检查清单 (Build & Test)"
            },
            ["toolkit.resetChecklist"] = new[] { "Reset Checklist", "Reiniciar checklist", "リセット", "Réinitialiser", "초기화", "重置清单" },

            ["check.0"] = new[]
            {
                "Late Joiners: Client 2 receives current synced state immediately upon joining",
                "Late Joiners: Cliente 2 recibe el estado actual al entrar sin tocar nada",
                "途中参加：Client 2 が入室直後に最新の同期状態を受け取れる",
                "Nouveaux arrivants : Client 2 reçoit l'état synchronisé dès l'entrée",
                "늦은 참가자: Client 2가 입장 즉시 현재 동기화 상태를 수신함",
                "后进玩家：客户端 2 加入后立即收到当前同步状态"
            },
            ["check.1"] = new[]
            {
                "Ownership: Ownership transfers cleanly between Client 1 and Client 2 without rollbacks",
                "Ownership: Cambio de dueño entre Cliente 1 y Cliente 2 sin reversiones",
                "Ownership：Client 1 と 2 の間で所有権移行が巻き戻らず動作する",
                "Propriété : Transfert entre Client 1 et Client 2 sans retour arrière",
                "소유권: Client 1과 2 간 소유권 이전이 되돌아가지 않음",
                "所有权：客户端 1 与客户端 2 之间切换所有权无回滚"
            },
            ["check.2"] = new[]
            {
                "Disconnects: Turn/ownership does not lock if the current owner leaves",
                "Salida de jugador: Turnos / ownership no se bloquean si sale el dueño",
                "退出時：Owner や手番プレイヤーが抜けても進行がロックされない",
                "Déconnexion : Le tour ou la propriété ne reste pas bloqué au départ",
                "퇴장 처리: 현재 소유자 퇴장 시 턴/소유권이 잠기지 않음",
                "玩家离开：当前所有者离开后回合与所有权不卡死"
            },
            ["check.3"] = new[]
            {
                "Congestion: Check Networking.IsClogged & 0 serialization failures in SyncSentryMonitor",
                "Congestión: Revisar Networking.IsClogged y 0 fallos en SyncSentryMonitor",
                "輻輳監視：Monitor 上で IsClogged 悪化や失敗数増加がない",
                "Congestion : Vérifier IsClogged et 0 échec dans SyncSentryMonitor",
                "혼잡도: SyncSentryMonitor에서 IsClogged 및 실패 0건 확인",
                "网络拥塞：在监视器检查 Networking.IsClogged 与 0 次序列化失败"
            },
            ["check.4"] = new[]
            {
                "Quest Compatibility: Verify Android build and on-device behavior",
                "Compatibilidad Quest: Validar compilación y prueba en target Android",
                "Quest 対応：Android ターゲットでのビルドと実機動作確認",
                "Compatibilité Quest : Valider le build et test sur cible Android",
                "Quest 호환성: Android 빌드 및 기기 테스트 검증",
                "Quest 兼容性：验证 Android 构建与实机表现"
            },

            ["backups.emptyTitle"] = new[]
            {
                "No backups saved yet.",
                "No hay respaldos guardados todavía.",
                "保存されたバックアップはまだありません。",
                "Aucune sauvegarde enregistrée pour le moment.",
                "아직 저장된 백업이 없습니다.",
                "尚无已保存的备份。"
            },
            ["backups.emptyBody"] = new[]
            {
                "Whenever you apply a fix in SyncSentry, a pre-edit backup appears here for one-click Undo.",
                "Cada vez que apliques un fix en SyncSentry, aquí aparecerá una copia previa para deshacer en un clic.",
                "SyncSentry で修正を適用すると、ワンクリックで元に戻せるバックアップが表示されます。",
                "À chaque correctif appliqué, une copie de sauvegarde apparaît ici pour annuler en un clic.",
                "SyncSentry에서 수정을 적용하면 원클릭 복원을 위한 백업이 여기에 표시됩니다.",
                "每次在 SyncSentry 中应用修复时，这里都会保存副本以便一键撤回。"
            },
            ["backups.undo"] = new[] { "Undo", "Deshacer", "元に戻す", "Annuler", "되돌리기", "撤回" },
            ["backups.restored"] = new[] { "Backup restored.", "Respaldo restaurado.", "バックアップを復元しました。", "Sauvegarde restaurée.", "백업이 복원되었습니다.", "已恢复备份。" },
            ["backups.notFound"] = new[] { "Backup file not found on disk.", "No se encontró el respaldo en disco.", "バックアップが見つかりません。", "Sauvegarde introuvable sur le disque.", "디스크에서 백업을 찾지 못했습니다.", "磁盘上未找到该备份文件。" },

            ["dialog.ok"] = new[] { "OK", "Aceptar", "OK", "OK", "확인", "确定" },
            ["dialog.lastOp"] = new[] { "Last operation: {0}", "Última operación: {0}", "前回の操作: {0}", "Dernière opération : {0}", "최근 작업: {0}", "上次操作: {0}" },
            ["dialog.ambiguous"] = new[]
            {
                "This case is ambiguous or no longer needs an automatic rewrite. Review the explanation to update it manually.",
                "Este caso es ambiguo o ya no requiere cambios automáticos. Revisa la explicación para resolverlo manualmente.",
                "制御フローが複雑なため自動修正できません。説明に沿って手動で修正してください。",
                "Ce cas est ambigu ou ne nécessite plus de réécriture automatique. Consultez l'explication.",
                "흐름이 모호하여 자동 수정할 수 없습니다. 설명을 참고해 수동으로 수정하세요.",
                "此情况分支较复杂或已无需自动修改，请根据说明手动处理。"
            },
            ["dialog.requiresApprovalNote"] = new[]
            {
                "REQUIRES APPROVAL — Review the side effects before confirming:\n",
                "REQUIERE APROBACIÓN — Revisa el efecto antes de confirmar:\n",
                "要承認 — 適用前に変更内容と影響範囲を確認してください:\n",
                "APPROBATION REQUISE — Vérifiez l'effet avant de confirmer :\n",
                "승인 필요 — 적용 전 변경 영향도를 확인하세요:\n",
                "需要审批 — 请先确认变更影响后再继续：\n"
            },
            ["dialog.noSafeFixes"] = new[]
            {
                "There are no Safe fixes pending.",
                "No hay arreglos seguros pendientes de aplicar.",
                "適用待ちの安全な自動修正はありません。",
                "Aucun correctif sûr en attente.",
                "대기 중인 안전 수정 항목이 없습니다.",
                "当前没有待处理的“安全”修复。"
            },
            ["dialog.batchTitle"] = new[] { "Confirm Safe Fixes", "Confirmar arreglos seguros", "安全修正の一括適用を確認", "Confirmer les correctifs sûrs", "안전 수정 일괄 적용 확인", "确认批量安全修复" },
            ["dialog.batchSummary"] = new[]
            {
                "{0} safe fix(es) will be applied across {1} file(s), with automatic backup and UdonSharp compile check (auto-rollback on error).",
                "Se aplicarán {0} arreglo(s) seguro(s) en {1} archivo(s). Se creará respaldo y se compilará con UdonSharp (con reversión automática si falla).",
                "{1} 個のファイルに {0} 件の安全な修正を適用します（バックアップ＋UdonSharp コンパイル検証・失敗時自動ロールバック）。",
                "{0} correctif(s) sûr(s) seront appliqués sur {1} fichier(s), avec sauvegarde et vérification UdonSharp.",
                "{1}개 파일에 안전 수정 {0}건을 적용합니다(백업 및 UdonSharp 컴파일 검증·실패 시 자동 복구).",
                "将在 {1} 个文件中应用 {0} 项安全修复，并在应用前备份且进行 UdonSharp 编译校验（失败自动回滚）。"
            },
            ["dialog.previewTitle"] = new[] { "Preview Changes — {0}", "Ver cambios — {0}", "変更プレビュー — {0}", "Aperçu — {0}", "변경 미리보기 — {0}", "预览更改 — {0}" },
            ["dialog.confirmTitle"] = new[] { "Confirm Fix — {0}", "Confirmar arreglo — {0}", "修正の確定 — {0}", "Confirmer — {0}", "수정 확인 — {0}", "确认修复 — {0}" },
            ["dialog.exportTitle"] = new[] { "Export SyncSentry Report", "Exportar reporte SyncSentry", "SyncSentry レポート出力", "Exporter le rapport SyncSentry", "SyncSentry 리포트 내보내기", "导出 SyncSentry 报告" },
            ["dialog.exported"] = new[] { "Report exported: {0}", "Reporte exportado: {0}", "出力完了: {0}", "Rapport exporté : {0}", "리포트 내보냄: {0}", "报告已导出: {0}" },
            ["dialog.noGuide"] = new[] { "Docs/TestingGuide.md not found.", "No se encontró Docs/TestingGuide.md.", "Docs/TestingGuide.md が見つかりません。", "Docs/TestingGuide.md introuvable.", "Docs/TestingGuide.md를 찾지 못했습니다.", "未找到 Docs/TestingGuide.md。" },

            ["diff.defaultTitle"] = new[] { "Change Preview", "Vista previa de cambios", "変更プレビュー", "Aperçu des modifications", "변경 사항 미리보기", "更改预览" },
            ["diff.noChanges"] = new[]
            {
                "No automatic changes are applicable for this case.",
                "No hay cambios automáticos aplicables para este caso.",
                "この項目に適用できる自動修正はありません。",
                "Aucune modification automatique applicable.",
                "이 항목에 적용할 자동 변경 사항이 없습니다.",
                "此项没有适用的自动更改。"
            },
            ["diff.syntaxError"] = new[] { "Syntax error detected: {0}", "Error de sintaxis detectado: {0}", "構文エラーを検出: {0}", "Erreur de syntaxe détectée : {0}", "구문 오류 감지: {0}", "检测到语法错误: {0}" },
            ["diff.noDiff"] = new[] { "(No changes)", "(Sin cambios)", "(変更なし)", "(Aucun changement)", "(변경 없음)", "(无更改)" },
            ["diff.cancel"] = new[] { "Cancel", "Cancelar", "キャンセル", "Annuler", "취소", "取消" },
            ["diff.confirmApply"] = new[] { "Confirm & Apply", "Confirmar y aplicar", "確定して適用", "Confirmer et appliquer", "확인 및 적용", "确认并应用" },
            ["diff.close"] = new[] { "Close", "Cerrar", "閉じる", "Fermer", "닫기", "关闭" }
        };

        public static IReadOnlyCollection<string> AllKeys => Table.Keys;

        public static SyncSentryLanguage Current
        {
            get
            {
                int stored = EditorPrefs.GetInt(PrefKey, -1);
                if (stored >= 0 && stored <= (int)SyncSentryLanguage.Zh)
                {
                    return (SyncSentryLanguage)stored;
                }
                return DetectDefaultLanguage();
            }
            set => EditorPrefs.SetInt(PrefKey, Mathf.Clamp((int)value, 0, (int)SyncSentryLanguage.Zh));
        }

        public static string Get(string key) => Get(key, Current);

        public static string Get(string key, SyncSentryLanguage lang)
        {
            if (string.IsNullOrEmpty(key) || !Table.TryGetValue(key, out string[] values))
            {
                return key ?? string.Empty;
            }

            int idx = (int)lang;
            if (idx < 0 || idx >= values.Length || string.IsNullOrEmpty(values[idx]))
            {
                return values[0];
            }
            return values[idx];
        }

        public static string Format(string key, params object[] args)
        {
            return string.Format(Get(key), args);
        }

        private static SyncSentryLanguage DetectDefaultLanguage()
        {
            switch (Application.systemLanguage)
            {
                case SystemLanguage.Spanish: return SyncSentryLanguage.Es;
                case SystemLanguage.Japanese: return SyncSentryLanguage.Ja;
                case SystemLanguage.French: return SyncSentryLanguage.Fr;
                case SystemLanguage.Korean: return SyncSentryLanguage.Ko;
                case SystemLanguage.Chinese:
                case SystemLanguage.ChineseSimplified:
                case SystemLanguage.ChineseTraditional: return SyncSentryLanguage.Zh;
                default: return SyncSentryLanguage.En;
            }
        }
    }
}
