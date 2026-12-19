;;; ==============================================================================
;;; LỆNH CAD: XP — QUÉT CHỌN NHIỀU CHI TIẾT ĐẨY THẲNG VÀO PHẦN MỀM XẾP PHÔI
;;; Tương thích: CADian 2026 Classic (IntelliCAD) & AutoCAD mọi phiên bản.
;;; Cách nạp 1 lần: Gõ APPLOAD -> chọn CAD_SendToXepPhoi.lsp (hoặc thêm vào Startup Suite).
;;; Cách dùng: Quét chọn các chi tiết trên CAD rồi gõ lệnh XP (hoặc gõ XP rồi quét).
;;; ==============================================================================

(vl-load-com)

;; Nếu anh đặt XepPhoi.exe ở thư mục khác, điền đường dẫn vào đây (dùng \\ hoặc /):
(setq *XP-EXE-PATH* nil)

(defun XP:FindExe ( / cand1 cand2)
  (cond
    ((and *XP-EXE-PATH* (findfile *XP-EXE-PATH*)) *XP-EXE-PATH*)
    ((findfile "C:\\Users\\Admin\\Desktop\\DUC\\XEP PHOI\\XepPhoi.exe")
     "C:\\Users\\Admin\\Desktop\\DUC\\XEP PHOI\\XepPhoi.exe")
    ((setq cand1 (findfile "XepPhoi.exe")) cand1)
    (T
     (setq cand2 (findfile "CAD_SendToXepPhoi.lsp"))
     (if cand2
       (findfile (strcat (vl-filename-directory cand2) "\\XepPhoi.exe"))
       nil
     )
    )
  )
)

(defun XP:SafeCmd (fn / n)
  (vl-catch-all-apply fn)
  ;; chi ket thuc lenh dang do (bit 1); bit 32 = LISP dang chay -> khong duoc lap vo han
  (setq n 0)
  (while (and (= 1 (logand 1 (getvar "CMDACTIVE"))) (< n 10))
    (command "")
    (setq n (1+ n))
  )
)

(defun C:XP ( / ss exePath tempDir outDxf oldFiledia oldCmdEcho wsh cmdLine)
  (setq ss (ssget "_I"))
  (if (not ss)
    (progn
      (princ "\n[XepPhoi] Quet chon cac chi tiet can day sang Xep Phoi: ")
      (setq ss (ssget))
    )
  )

  (if (not ss)
    (progn
      (princ "\n[XepPhoi] Chua chon doi tuong nao.")
      (princ)
    )
    (progn
      (setq exePath (XP:FindExe))
      (if (not exePath)
        (alert "Khong tim thay XepPhoi.exe!\nHay dat file CAD_SendToXepPhoi.lsp cung thu muc voi XepPhoi.exe hoac dien duong dan vao bien *XP-EXE-PATH*.")
        (progn
          (setq tempDir (getenv "TEMP"))
          (if (or (not tempDir) (= tempDir "")) (setq tempDir "C:\\Windows\\Temp"))
          (setq outDxf (strcat tempDir "\\XepPhoi_CAD_" (rtos (* (getvar "CDATE") 1000000.0) 2 0) ".dxf"))
          (if (findfile outDxf) (vl-file-delete outDxf))

          (setq oldFiledia (getvar "FILEDIA"))
          (setq oldCmdEcho (getvar "CMDECHO"))
          (setvar "FILEDIA" 0)
          (setvar "CMDECHO" 0)

          ;; Thu xuat doi tuong da chon theo chuan AutoCAD (_O) hoac IntelliCAD/CADian (_E)
          (XP:SafeCmd '(lambda () (command "_.DXFOUT" outDxf "_O" ss "" "16")))
          (if (not (findfile outDxf))
            (XP:SafeCmd '(lambda () (command "_.DXFOUT" outDxf "_E" ss "" "16")))
          )

          (setvar "FILEDIA" oldFiledia)
          (setvar "CMDECHO" oldCmdEcho)

          (if (findfile outDxf)
            (progn
              (setq cmdLine (strcat "\"" exePath "\" --multi \"" outDxf "\""))
              (vl-catch-all-apply
                '(lambda ()
                   (setq wsh (vlax-create-object "WScript.Shell"))
                   (vlax-invoke-method wsh 'Run cmdLine 1 :vlax-false)
                   (vlax-release-object wsh)
                 )
              )
              (princ (strcat "\n[XepPhoi] Da day " (itoa (sslength ss)) " doi tuong sang XepPhoi.exe!"))
            )
            (alert "Khong xuat duoc file DXF tam tu CAD. Hay thu chon lai doi tuong va go XP.")
          )
        )
      )
    )
  )
  (princ)
)

(princ "\n>>> Da nap lenh [XP] - Quet chon chi tiet va go XP de day thang sang Xep Phoi! <<<")
(princ)
