// Google Apps Script for 원내PC현황DB (Nature Screensaver v2.0 Advanced Inventory)
// 시트: https://docs.google.com/spreadsheets/d/1syRt7u4Tn8-5XCDQ4hvSTmlJZnMPzgPbm-q04XCoUM4/edit
// 설치: 위 시트에서 [확장 프로그램] -> [Apps Script]에 붙여넣고 [배포] -> [새 배포] -> [웹 앱] (액세스: 모든 사용자)

const SPREADSHEET_ID = "1syRt7u4Tn8-5XCDQ4hvSTmlJZnMPzgPbm-q04XCoUM4";
const SHEET_NAME = "PC현황"; // 첫 번째 시트 자동 사용 또는 생성
const SHARED_SECRET = ""; // 선택: 보안 토큰 설정 시 client-manifest.json의 inventoryApiKey와 동일하게 입력

const HEADERS = [
  "MAC주소", "PC이름", "로그인계정",
  "부서/위치(수동)", "담당자/용도(수동)", "비고(수동)",
  "PC형태", "배터리상태", "제조사/모델명", "메인보드/시리얼", "BIOS날짜",
  "CPU모델", "CPU코어/스레드", "RAM총량/사용률", "RAM슬롯/최대용량",
  "Win11지원(TPM/SecureBoot)", "GPU(모델/VRAM/드라이버)", "COM포트/주요USB장치",
  "C드라이브(여유/전체)", "기타드라이브", "디스크모델/타입", "디스크건강(SMART)", "디스크파티션",
  "내부IP", "IP방식/게이트웨이/DNS", "네트워크어댑터/링크속도", "유무선혼용/WiFi_SSID",
  "네트워크핑(게이트웨이/외부)", "공인IP", "공유폴더(매핑드라이브)", "모니터상세(수/해상도/모델)",
  "Windows에디션/빌드", "OS설치일", "최신윈도우업데이트", "화면보호기설정", "백신/방화벽", "보안체크(RDP/관리자계정)",
  "연속가동일/마지막부팅", "BSOD/비정상종료(7일)", "시스템오류(24시간)", "메모리TOP3프로세스",
  "프린터상태/대기열", "주요소프트웨어버전", "사용자폴더용량(바탕화면+다운로드)",
  "시작프로그램수/시계오차", "앱버전/슬라이드버전", "마지막보고일시", "동기화오류"
];

function getTargetSheet_() {
  const ss = SpreadsheetApp.getActiveSpreadsheet() || SpreadsheetApp.openById(SPREADSHEET_ID);
  let sheet = ss.getSheetByName(SHEET_NAME) || ss.getSheets()[0];
  if (!sheet) sheet = ss.insertSheet(SHEET_NAME);

  // 헤더가 없거나 1행이 비어 있으면 자동 초기화
  const firstCell = sheet.getRange(1, 1).getValue();
  if (!firstCell || firstCell !== HEADERS[0]) {
    sheet.getRange(1, 1, 1, HEADERS.length).setValues([HEADERS]);
    sheet.setFrozenRows(1);
    sheet.setFrozenColumns(3);
    sheet.getRange(1, 1, 1, HEADERS.length)
      .setBackground("#1e293b")
      .setFontColor("#ffffff")
      .setFontWeight("bold");
  }
  return sheet;
}

// 최초 1회 수동 실행용: 헤더 서식 및 기본 경고 색상(조건부 서식) 자동 적용
function setupSheetFormatting() {
  const sheet = getTargetSheet_();
  sheet.setFrozenRows(1);
  sheet.setFrozenColumns(3);
  sheet.getRange(1, 1, 1, HEADERS.length)
    .setBackground("#1e293b")
    .setFontColor("#ffffff")
    .setFontWeight("bold");
  // 수동 메모 열(4~6열) 헤더만 구분 색상 적용
  sheet.getRange(1, 4, 1, 3).setBackground("#0f766e");
  sheet.autoResizeColumns(1, HEADERS.length);
}

function doGet() {
  return ContentService.createTextOutput(JSON.stringify({
    status: "ok",
    serverTimeUtc: new Date().toISOString()
  })).setMimeType(ContentService.MimeType.JSON);
}

function doPost(e) {
  const lock = LockService.getScriptLock();
  if (!lock.tryLock(15000)) {
    return jsonResponse_({ status: "busy", message: "Lock timeout" });
  }

  try {
    const raw = (e && e.postData && e.postData.contents) ? e.postData.contents : "{}";
    const data = JSON.parse(raw);

    if (SHARED_SECRET && data.apiKey !== SHARED_SECRET) {
      return jsonResponse_({ status: "unauthorized" });
    }

    const sheet = getTargetSheet_();
    const mac = String(data.macAddress || "").trim();
    const machine = String(data.machineName || "").trim();
    const key = mac || machine || "UNKNOWN";

    const lastRow = sheet.getLastRow();
    let targetRow = -1;
    let existingManual = ["", "", ""];

    if (lastRow >= 2) {
      const existingKeys = sheet.getRange(2, 1, lastRow - 1, 6).getValues();
      for (let i = 0; i < existingKeys.length; i++) {
        const rowMac = String(existingKeys[i][0] || "").trim();
        const rowMachine = String(existingKeys[i][1] || "").trim();
        if ((mac && rowMac === mac) || (!mac && machine && rowMachine === machine)) {
          targetRow = i + 2;
          existingManual = [existingKeys[i][3] || "", existingKeys[i][4] || "", existingKeys[i][5] || ""];
          break;
        }
      }
    }

    const reportedAt = Utilities.formatDate(new Date(), "Asia/Seoul", "yyyy-MM-dd HH:mm:ss");
    const rowValues = [
      key,
      machine,
      data.userName || "",
      existingManual[0], // 부서/위치(수동) 보존
      existingManual[1], // 담당자/용도(수동) 보존
      existingManual[2], // 비고(수동) 보존
      data.pcType || "",
      data.battery || "",
      data.manufacturerModel || "",
      data.boardSerial || "",
      data.biosDate || "",
      data.cpuModel || "",
      data.cpuCoresThreads || "",
      data.ramSummary || "",
      data.ramSlotsMax || "",
      data.win11Readiness || "",
      data.gpuInfo || "",
      data.comAndUsb || "",
      data.cDrive || "",
      data.otherDrives || "",
      data.diskModels || "",
      data.diskHealth || "",
      data.diskPartition || "",
      data.internalIp || "",
      data.ipConfig || "",
      data.nicSpeed || "",
      data.dualNetWifi || "",
      data.pingLatency || "",
      data.publicIp || "",
      data.mappedDrives || "",
      data.monitors || "",
      data.osEditionBuild || "",
      data.osInstallDate || "",
      data.latestHotfix || "",
      data.screensaverPolicy || "",
      data.securityAvFw || "",
      data.securityRdpAdmin || "",
      data.uptimeInfo || "",
      data.bsodAndCrash7d || "",
      data.sysErrors24h || "",
      data.topMemoryProcs || "",
      data.printers || "",
      data.keySoftware || "",
      data.userFolderSize || "",
      data.startupAndClock || "",
      data.appAndSlideVersion || "",
      reportedAt,
      data.lastSyncError || ""
    ];

    if (targetRow === -1) {
      sheet.appendRow(rowValues);
      targetRow = sheet.getLastRow();
    } else {
      sheet.getRange(targetRow, 1, 1, rowValues.length).setValues([rowValues]);
    }

    return jsonResponse_({ status: "ok", row: targetRow, key: key, reportedAt: reportedAt });
  } catch (err) {
    return jsonResponse_({ status: "error", message: String(err) });
  } finally {
    lock.releaseLock();
  }
}

function jsonResponse_(obj) {
  return ContentService.createTextOutput(JSON.stringify(obj))
    .setMimeType(ContentService.MimeType.JSON);
}
