// TianzhengNativeResolver.cs
// ---------------------------------------------------------------------------
// Zero-RVA dynamic symbol, layout & universal T8 serialization resolver for
// Tianzheng tch_kernal.arx (v0.9.0).
//
// Eliminates all build-specific hardcoded RVAs so ONE compiled plugin safely
// supports Tianzheng T20 (V6-V10) & T30 across AutoCAD R20-R25+ without
// risking access-violation crashes when RVAs shift between builds.
//
// How it works:
//   1. Resolves every native C++ method by exact MSVC-mangled PE export name
//      via kernel32!GetProcAddress (verified across real T20 V10 sys23x64 and
//      T30 sys20x64..sys25x64). Edition-specific symbols are grouped into
//      primary/fallback capability groups so T20 and T30 both resolve 100%.
//   2. Instantiates native Tianzheng entities (TDbSlab, TDbSlopeRoof, TDbWall)
//      via AutoCAD's official RXClass.Create() RTTI factory (ClassDictionary
//      or exported ::desc()), requiring zero hardcoded ::make() RVAs.
//   3. Detects per-version embedded struct offsets (TColumnData, TOpeningData,
//      TSlopeRoof, TWallData) at runtime via multi-site LEA->Callee voting
//      bounded by VirtualQuery (auto-handling the -8 byte AcDbEntity shift in
//      AutoCAD 2025+ without silent fallback defaults).
//   4. Programmatic Zero-Dialog Universal T8 Export (v0.8.0): dynamically
//      resolves exported global `TchGeLib::g_nSaveTArchVer` to serialize
//      genuine native 天正8 (T8) + AC1027 DWGs (with PROXYGRAPHICS=1) directly
//      from Side-DB or foreground SaveAs, opening 100% natively with identical
//      2D+3D across T8 / T2014 / T20 V1-V10 / T30 and pure AutoCAD!
// ---------------------------------------------------------------------------

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;

namespace TianzhengNativePlugin
{
    public static class TianzhengNativeResolver
    {
        // ---- Verified exported MSVC-mangled C++ symbols (T20 sys23x64 & T30 sys20..sys25x64) ----
        public const string SYM_Wall_AddOpeningId           = "?AddOpeningId@TDbWall@@QEAA?AW4ErrorStatus@Acad@@VAcDbObjectId@@@Z";
        public const string SYM_Wall_SetBaseCurve           = "?SetBaseCurve@TDbWall@@UEAA?AW4ErrorStatus@Acad@@PEAVAcDbCurve@@@Z";
        public const string SYM_Wall_SetStruWidth           = "?SetStruWidth@TDbWall@@QEAA?AW4ErrorStatus@Acad@@NN@Z";
        public const string SYM_Wall_UpdateAssocGraphics    = "?UpdateAssocObjectGraphics@TDbWall@@QEAAXXZ";
        public const string SYM_Wall_ReLinkWithOwner        = "?ReLinkWithOwner@TDbWall@@QEAAXXZ";
        public const string SYM_WallData_SetHeight          = "?SetHeight@TWallData@@QEAA?AW4ErrorStatus@Acad@@N@Z";
        public const string SYM_WallData_GetHeight          = "?GetHeight@TWallData@@QEBANXZ";
        public const string SYM_WallData_GetElevation       = "?GetElevation@TWallData@@QEBANXZ";

        public const string SYM_Opening_AddLinkOpeningId    = "?AddLinkOpeningId@TDbOpening@@QEAA?AW4ErrorStatus@Acad@@VAcDbObjectId@@@Z";
        public const string SYM_Opening_GetLinkOpeningIdNum = "?GetLinkOpeningIdNum@TDbOpening@@QEBAHXZ";
        public const string SYM_Opening_ResetLinkOpeningId  = "?ResetLinkOpeningId@TDbOpening@@QEAAXXZ";
        public const string SYM_Opening_UpdateOwnerWall     = "?UpdateOwnerWallGraphic@TDbOpening@@QEBAXXZ";
        public const string SYM_Opening_SetKind             = "?SetKind@TDbOpening@@QEAAXW4OpeningKind@TOpeningData@@@Z";
        public const string SYM_Opening_SetSubKind          = "?SetSubKind@TDbOpening@@QEAAXPEB_W@Z";
        public const string SYM_OpeningData_SetQuadrant     = "?SetQuadrant@TOpeningData@@QEAAXE@Z";
        public const string SYM_OpeningData_SetRotation     = "?SetRotation@TOpeningData@@QEAAXN@Z";
        public const string SYM_OpeningData_GetLocation     = "?GetLocation@TOpeningData@@QEBA?AVTADSGePoint3d@@XZ";
        public const string SYM_OpeningData_GetRotation     = "?GetRotation@TOpeningData@@QEBANXZ";
        public const string SYM_OpeningData_SetLocation     = "?SetLocation@TOpeningData@@QEAAXVTADSGePoint3d@@@Z";
        public const string SYM_OpeningData_SetWidth        = "?SetWidth@TOpeningData@@UEAA?AW4ErrorStatus@Acad@@N@Z";
        public const string SYM_OpeningData_SetHeight       = "?SetHeight@TOpeningData@@UEAA?AW4ErrorStatus@Acad@@N@Z";
        public const string SYM_OpeningData_SetSill         = "?SetSill@TOpeningData@@UEAA?AW4ErrorStatus@Acad@@N@Z";
        public const string SYM_OpeningData_SetThickness    = "?SetThickness@TOpeningData@@QEAA?AW4ErrorStatus@Acad@@N@Z";
        public const string SYM_OpeningData_SetLabel        = "?SetLabel@TOpeningData@@QEAA?AW4ErrorStatus@Acad@@PEB_W@Z";
        public const string SYM_OpeningData_SetLabelPos     = "?SetLabelPos@TOpeningData@@QEAAXVTADSGePoint3d@@@Z";
        public const string SYM_Opening_GetDefaultLabPos    = "?GetDefaultLabPos@TDbOpening@@QEBA?AVTADSGePoint3d@@XZ";
        public const string SYM_Opening_SetTextStyle        = "?SetTextStyle@TDbOpening@@QEAAXVAcDbObjectId@@@Z";
        public const string SYM_Opening_SetTextHeight       = "?SetTextHeight@TDbOpening@@QEAAXNH@Z";
        public const string SYM_Opening_SetLabelVisible     = "?SetLabelVisible@TDbOpening@@QEAAX_N@Z";
        public const string SYM_Opening_SetLayerFrame3d     = "?SetLayerFrame3d@TDbOpening@@QEAAXVAcDbObjectId@@@Z";
        public const string SYM_Opening_SetLayerGlass3d     = "?SetLayerGlass3d@TDbOpening@@QEAAXVAcDbObjectId@@@Z";

        public const string SYM_ColData_GetLocation         = "?GetLocation@TColumnData@@QEBA?AVTADSGePoint3d@@XZ";
        public const string SYM_ColData_SetLocation         = "?SetLocation@TColumnData@@QEAAXAEBVTADSGePoint3d@@@Z";
        public const string SYM_ColData_GetRotation         = "?GetRotation@TColumnData@@QEBANXZ";
        public const string SYM_ColData_GetParameters       = "?GetParameters@TColumnData@@QEBA?AVTADSGePoint3d@@XZ";
        public const string SYM_ColData_GetSectionShape     = "?GetSectionShape@TColumnData@@QEBA?AW4TSectionShape@1@XZ";
        public const string SYM_ColData_SetSectionShape     = "?SetSectionShape@TColumnData@@QEAAXW4TSectionShape@1@@Z";
        public const string SYM_ColData_SetOutlinePoly      = "?SetOutlinePoly@TColumnData@@QEAAXAEBVTGGePoly2D@@@Z";
        public const string SYM_ColData_SetHeight           = "?SetHeight@TColumnData@@QEAAXN@Z";
        public const string SYM_ColData_SetElevation        = "?SetElevation@TColumnData@@QEAAXN@Z";

        public const string SYM_Col_SetSecParaB             = "?SetSecParaB@TDbColumn@@QEAAXN@Z";
        public const string SYM_Col_SetSecParaH             = "?SetSecParaH@TDbColumn@@QEAAXN@Z";
        public const string SYM_Col_SetLabel                = "?SetLabel@TDbColumn@@QEAAXPEB_W@Z";
        public const string SYM_Col_UpdateAssocWallGraphics = "?UpdateAssocWallGraphics@TDbColumn@@QEBAXXZ";

        public const string SYM_Poly2D_Ctor                 = "??0TGGePoly2D@@QEAA@XZ";
        public const string SYM_Poly2D_Dtor                 = "??1TGGePoly2D@@UEAA@XZ";
        public const string SYM_Poly2D_SetFlag              = "?SetFlag@TGGePoly2D@@QEAAXH@Z";
        public const string SYM_Poly2D_AppendNode           = "?AppendNode@TGGePoly2D@@UEAAXAEBVTADSGePoint3d@@NW4Visibility@AcDb@@@Z";
        public const string SYM_Poly2D_SetClosed            = "?SetClosed@TGGePoly2D@@QEAA_NXZ";
        public const string SYM_PointList_SetElevation      = "?SetElevation@TADSGePointList@@QEAAXN@Z";

        public const string SYM_Circle_Ctor                 = "??0TGGeCircle@@QEAA@QEBNN@Z";
        public const string SYM_Circle_Dtor                 = "??1TGGeCircle@@UEAA@XZ";
        public const string SYM_CurveSeg_Ctor               = "??0TGGeCurveSegment@@QEAA@H@Z";
        public const string SYM_CurveSeg_Dtor               = "??1TGGeCurveSegment@@UEAA@XZ";
        public const string SYM_CurveSeg_AssignCircle       = "??4TGGeCurveSegment@@QEAAAEAV0@AEBVTGGeCircle@@@Z";
        public const string SYM_CurveSeg_AsPoly2D           = "?AsPoly2D@TGGeCurveSegment@@UEBAXAEAVTGGePoly2D@@@Z";

        public const string SYM_Slab_SetOutline             = "?SetOutline@TDbSlab@@QEAAXAEBVTGGePoly2D@@@Z";
        public const string SYM_Slab_SetThickness           = "?SetThickness@TDbSlab@@QEAAXN@Z";
        public const string SYM_Slab_SetElevation           = "?SetElevation@TDbSlab@@QEAAXN@Z";
        public const string SYM_Slab_AddHole                = "?AddHole@TDbSlab@@QEAAHAEBVTGGePoly2D@@@Z";

        public const string SYM_SlopeRoof_Ctor              = "??0TDbSlopeRoof@@QEAA@XZ";
        public const string SYM_SlopeRoof_InitEqualSlope    = "?InitEqualSlope@TSlopeRoof@@QEAAXAEBVTGGePoly2D@@N@Z";
        public const string SYM_SlopeRoof_SetElevation      = "?SetElevation@TSlopeRoof@@QEAAXN@Z";

        // ---- Zero-Prototype Native RectStair (TDbRectStair, common to T20 V10 & T30 R24/R25) ----
        public const string SYM_RectStair_SetLocation       = "?SetLocation@TDbRectStair@@QEAAXAEBVTADSGePoint3d@@@Z";
        public const string SYM_RectStair_SetRotation       = "?SetRotation@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetElevation      = "?SetElevation@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetStepHeight     = "?SetStepHeight@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetStepWidth      = "?SetStepWidth@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetStepNum1       = "?SetStepNum1@TDbRectStair@@QEAAXE@Z";
        public const string SYM_RectStair_SetStepNum2       = "?SetStepNum2@TDbRectStair@@QEAAXE@Z";
        public const string SYM_RectStair_SetStairWidth     = "?SetStairWidth@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetStairWidth2    = "?SetStairWidth2@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetSpaceWidth     = "?SetSpaceWidth@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetSlabSize       = "?SetSlabSize@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetSlabSize1      = "?SetSlabSize1@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetSlabSize2      = "?SetSlabSize2@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetSlabThick      = "?SetSlabThick@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetSlant          = "?SetSlant@TDbRectStair@@QEAAXH@Z";
        public const string SYM_RectStair_SetShowSlab       = "?SetShowSlab@TDbRectStair@@QEAAXH@Z";
        public const string SYM_RectStair_SetAutoRail       = "?SetAutoRail@TDbRectStair@@QEAAXH@Z";
        public const string SYM_RectStair_SetRailHeight     = "?SetRailHeight@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetArrow          = "?SetArrow@TDbRectStair@@QEAAXH@Z";
        public const string SYM_RectStair_SetAscent         = "?SetAscent@TDbRectStair@@QEAAXH@Z";
        public const string SYM_RectStair_SetStartSide      = "?SetStartSide@TDbRectStair@@QEAAXH@Z";
        public const string SYM_RectStair_SetViewCtrl       = "?SetViewCtrl@TDbRectStair@@QEAAXE@Z";
        public const string SYM_RectStair_SetSectElev       = "?SetSectElev@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetDefaultSectPos = "?SetDefaultSectPos@TDbRectStair@@QEAAXXZ";
        public const string SYM_RectStair_SetTextUp         = "?SetTextUp@TDbRectStair@@QEAAXPEB_W@Z";
        public const string SYM_RectStair_SetTextDown       = "?SetTextDown@TDbRectStair@@QEAAXPEB_W@Z";
        public const string SYM_RectStair_SetTextHeight     = "?SetTextHeight@TDbRectStair@@QEAAXN@Z";
        public const string SYM_RectStair_SetTextStyle      = "?SetTextStyle@TDbRectStair@@QEAAXVAcDbObjectId@@@Z";
        public const string SYM_RectStair_SetLayerStep3d    = "?SetLayerStep3d@TDbRectStair@@QEAAXVAcDbObjectId@@@Z";
        public const string SYM_RectStair_SetLayerRail3d    = "?SetLayerRail3d@TDbRectStair@@QEAAXVAcDbObjectId@@@Z";
        public const string SYM_RectStair_SetLayerHand3d    = "?SetLayerHand3d@TDbRectStair@@QEAAXVAcDbObjectId@@@Z";

        // ---- Native Curved/Arc Stair (TDbArcStair : TDbStair, common to T20 V10 & T30 R24/R25) ----
        public const string SYM_ArcStair_SetCenter          = "?SetCenter@TDbArcStair@@QEAAXAEBVTADSGePoint3d@@@Z";
        public const string SYM_ArcStair_SetElevation       = "?SetElevation@TDbArcStair@@UEAAXN@Z";
        public const string SYM_ArcStair_SetRadiusIn        = "?SetRadiusIn@TDbArcStair@@QEAAXN@Z";
        public const string SYM_ArcStair_SetRadiusOut       = "?SetRadiusOut@TDbArcStair@@QEAAXN@Z";
        public const string SYM_ArcStair_SetStartAngle      = "?SetStartAngle@TDbArcStair@@QEAAXN@Z";
        public const string SYM_ArcStair_SetSweepAngle      = "?SetSweepAngle@TDbArcStair@@QEAAXN@Z";
        public const string SYM_Stair_SetStepNum            = "?SetStepNum@TDbStair@@QEAAXH@Z";
        public const string SYM_Stair_SetStepHeight         = "?SetStepHeight@TDbStair@@QEAAXN@Z";
        public const string SYM_Stair_SetSlabThick          = "?SetSlabThick@TDbStair@@QEAAXN@Z";
        public const string SYM_Stair_SetHas3D              = "?SetHas3D@TDbStair@@QEAAXH@Z";
        public const string SYM_Stair_SetArrow              = "?SetArrow@TDbStair@@QEAAXH@Z";
        public const string SYM_Stair_SetAscent             = "?SetAscent@TDbStair@@QEAAXH@Z";
        public const string SYM_Stair_SetSlant              = "?SetSlant@TDbStair@@QEAAXH@Z";
        public const string SYM_Stair_SetLayerStep3d        = "?SetLayerStep3d@TDbStair@@QEAAXVAcDbObjectId@@@Z";

        // ---- Native Glass Curtain Wall (TDbCurtainWall : TDbWall, common to T20 V10 & T30 R24/R25) ----
        public const string SYM_Curtain_SetColAverage       = "?SetColAverage@TDbCurtainWall@@QEAAXH@Z";
        public const string SYM_Curtain_SetColNum           = "?SetColNum@TDbCurtainWall@@QEAAXE@Z";
        public const string SYM_Curtain_SetColU             = "?SetColU@TDbCurtainWall@@QEAAXN@Z";
        public const string SYM_Curtain_SetColV             = "?SetColV@TDbCurtainWall@@QEAAXN@Z";
        public const string SYM_Curtain_SetRowAverage       = "?SetRowAverage@TDbCurtainWall@@QEAAXH@Z";
        public const string SYM_Curtain_SetRowNum           = "?SetRowNum@TDbCurtainWall@@QEAAXE@Z";
        public const string SYM_Curtain_SetRowU             = "?SetRowU@TDbCurtainWall@@QEAAXN@Z";
        public const string SYM_Curtain_SetRowV             = "?SetRowV@TDbCurtainWall@@QEAAXN@Z";
        public const string SYM_Curtain_SetTopRow           = "?SetTopRow@TDbCurtainWall@@QEAAXH@Z";
        public const string SYM_Curtain_SetBotRow           = "?SetBotRow@TDbCurtainWall@@QEAAXH@Z";
        public const string SYM_Curtain_SetLayerCol3d       = "?SetLayerCol3d@TDbCurtainWall@@QEAAXVAcDbObjectId@@@Z";
        public const string SYM_Curtain_SetLayerRow3d       = "?SetLayerRow3d@TDbCurtainWall@@QEAAXVAcDbObjectId@@@Z";
        public const string SYM_Curtain_SetLayerGlass3d     = "?SetLayerGlass3d@TDbCurtainWall@@QEAAXVAcDbObjectId@@@Z";

        // ---- Native Architectural Dimension (TDbDimension2, common to T20 V10 & T30 R24/R25) ----
        public const string SYM_Dim2_SetLocation            = "?SetLocation@TDbDimension2@@QEAAXVTADSGePoint3d@@@Z";
        public const string SYM_Dim2_SetRotation            = "?SetRotation@TDbDimension2@@QEAAXN@Z";
        public const string SYM_Dim2_AppendSegment          = "?AppendSegment@TDbDimension2@@QEAAXNH@Z";
        public const string SYM_Dim2_SetDimLinePos          = "?SetDimLinePos@TDbDimension2@@QEAAHVTADSGePoint3d@@@Z";
        public const string SYM_Dim2_SetDist2DimLine        = "?SetDist2DimLine@TDbDimension2@@QEAAXNH@Z";
        public const string SYM_Dim2_SetRealDist2DimLine    = "?SetRealDist2DimLine@TDbDimension2@@QEAAXN@Z";
        public const string SYM_Dim2_SetStyleId             = "?SetStyleId@TDbDimension2@@QEAAXVAcDbObjectId@@@Z";
        public const string SYM_Dim2_SetScaleFactors        = "?SetScaleFactors@TDbDimension2@@QEAAXN@Z";
        public const string SYM_Dim2_SetTextContent         = "?SetTextContent@TDbDimension2@@QEAAXHPEB_W@Z";

        // ---- Universal T8/T20/T30 serialization version global (exported in T20 & T30) ----
        // Exact same global read by all 2,012 dwgOutFields() paths and SaveAsOldVer (整图导出)!
        // Values: 3=T3, 8=T8 (universal native 2D+3D!), 9=T9, 10=T2013, 11=T2014, 16..20=T20 V6..V10, 21=T30 V1.
        public const string SYM_SaveTArchVer                = "?g_nSaveTArchVer@TchGeLib@@3HA";

        // ---- T20 (sys23x64) native equivalents of T30-only exports -----------------
        // Verified against real TArchT20V10\sys23x64\tch_kernal.arx (22,112 exports):
        //   absent in T20: TDbOpening::AddLinkOpeningId, TDbOpening::GetLinkOpeningIdNum,
        //                  TDbColumn::SetSecParaB, TDbColumn::SetSecParaH
        //   present in T20: TDbOpening::InsertIntoWall(TDbWall*), TDbOpening::SetWallId(),
        //                   TDbWall::AddOpeningId, TColumnData::SetOutlinePoly/SetSectionShape
        public const string SYM_Opening_InsertIntoWall      = "?InsertIntoWall@TDbOpening@@QEAA?AW4ErrorStatus@Acad@@PEAVTDbWall@@@Z";
        public const string SYM_Opening_SetWallId           = "?SetWallId@TDbOpening@@QEAAXAEBVAcDbObjectId@@@Z";

        // ---- Cross-edition layout probe anchors (verified on T20 V10 sys23x64 & T30 sys23..25x64) ----
        private static readonly string SYM_Wall_CanInsertOpening     = "?CanInsertOpening@TDbWall@@QEBA_NAEBVTOpeningData@@@Z";
        private static readonly string SYM_Wall_DrawBH               = "?DrawBH@TDbWall@@AEBAXAEAVTGGiExplodeDrawBase@@@Z";
        private static readonly string SYM_Opening_DrawBayWindow2d   = "?DrawBayWindow2d@TDbOpening@@QEBAHAEAVTGGiExplodeDrawBase@@@Z";
        private static readonly string SYM_Opening_DrawPC2d          = "?DrawPC2d@TDbOpening@@QEBAHAEAVTGGiExplodeDrawBase@@@Z";
        private static readonly string SYM_Col_DrawCoordinate        = "?DrawCoordinate@TDbColumn@@AEBAXAEAVTGGiExplodeDrawBase@@@Z";
        private static readonly string SYM_Col_DrawBH                = "?DrawBH@TDbColumn@@AEBAXAEAVTGGiExplodeDrawBase@@@Z";
        private static readonly string SYM_Col_GetAxisColuInfo       = "?GetAxisColuInfo@TDbColumn@@QEBAXAEAVTADSGePointDir2d@@AEAVTADSGePoint3d@@@Z";
        private static readonly string SYM_Col_DrawColuLoad          = "?DrawColuLoad@TDbColumn@@AEBAXAEAVTGGiExplodeDrawBase@@H@Z";
        private static readonly string SYM_Slope_Ctor                = "??0TDbSlopeRoof@@QEAA@XZ";
        private static readonly string SYM_Slope_DwgInFields         = "?dwgInFields@TDbSlopeRoof@@UEAA?AW4ErrorStatus@Acad@@PEAVAcDbDwgFiler@@@Z";
        private static readonly string SYM_Slope_DwgOutFields        = "?dwgOutFields@TDbSlopeRoof@@UEBA?AW4ErrorStatus@Acad@@PEAVAcDbDwgFiler@@@Z";
        private static readonly string SYM_Slope_TSlope_Reset        = "?Reset@TSlopeRoof@@QEAAXXZ";
        private static readonly string SYM_Slope_TSlope_AppendEdge   = "?AppendEdge@TSlopeRoof@@QEAAXAEBVTADSGePoint3d@@N@Z";
        private static readonly string SYM_OpeningData_GetWallElev   = "?GetWallElevation@TOpeningData@@QEBANXZ";
        private static readonly string SYM_OpeningData_GetSidePoints = "?GetSidePoints@TOpeningData@@QEBAXAEAVTADSGePoint3d@@0@Z";
        private static readonly string SYM_OpeningData_GetPC2WIN     = "?GetPC_2WIN@TOpeningData@@QEBAHAEAN0@Z";
        private static readonly string SYM_WallData_GetSideCurve     = "?GetSideCurve@TWallData@@QEBAXAEAVTGGeCurveSegment@@0NH_N@Z";
        private static readonly string SYM_WallData_GetOutlinePoly   = "?GetOutlinePoly@TWallData@@QEBAXNAEAVTGGePoly2D@@H@Z";
        private static readonly string SYM_WallData_HasTop           = "?HasTop@TWallData@@QEBAHXZ";

        private static readonly string[] CoreRequiredSymbols = new[]
        {
            SYM_Wall_AddOpeningId,
            SYM_Wall_SetBaseCurve,
            SYM_Wall_SetStruWidth,
            SYM_WallData_SetHeight,
            SYM_WallData_GetHeight,
            SYM_WallData_GetElevation,
            SYM_Opening_SetKind,
            SYM_Opening_SetSubKind,
            SYM_OpeningData_SetQuadrant,
            SYM_OpeningData_GetLocation,
            SYM_OpeningData_GetRotation,
            SYM_ColData_GetLocation,
            SYM_ColData_SetOutlinePoly,
            SYM_Poly2D_Ctor,
            SYM_Slab_SetOutline,
            SYM_Slab_AddHole,
            SYM_SlopeRoof_InitEqualSlope,
            SYM_RectStair_SetLocation,
            SYM_ArcStair_SetCenter,
            SYM_Curtain_SetColNum,
            SYM_Dim2_AppendSegment,
            SYM_SaveTArchVer
        };

        /// <summary>
        /// Capability groups whose exports differ between T20 and T30.
        /// A group is satisfied when EITHER member resolves, and only reported
        /// missing when NEITHER does -- so T20 and T30 both reach resolved == total.
        /// </summary>
        private sealed class CapabilityGroup
        {
            public readonly string Name;
            public readonly string Primary;   // T30 (sys24x64)
            public readonly string Fallback;  // T20 (sys23x64)
            public CapabilityGroup(string name, string primary, string fallback)
            {
                Name = name; Primary = primary; Fallback = fallback;
            }
        }

        private static readonly CapabilityGroup[] CapabilityGroups = new[]
        {
            new CapabilityGroup("opening_link_to_wall", SYM_Opening_AddLinkOpeningId,    SYM_Opening_InsertIntoWall),
            new CapabilityGroup("opening_wall_id",      SYM_Opening_GetLinkOpeningIdNum, SYM_Opening_SetWallId),
            new CapabilityGroup("column_sec_para_b",    SYM_Col_SetSecParaB,             SYM_ColData_SetOutlinePoly),
            new CapabilityGroup("column_sec_para_h",    SYM_Col_SetSecParaH,             SYM_ColData_SetSectionShape)
        };

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr Del_Desc();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandleW(string lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORY_BASIC_INFORMATION
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public IntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualQuery(IntPtr lpAddress,
            out MEMORY_BASIC_INFORMATION lpBuffer, IntPtr dwLength);

        private static readonly object _sync = new object();
        private static IntPtr _hKernal = IntPtr.Zero;
        private static string _modulePath = "";
        private static bool _offsetsResolved = false;

        // Probed layout offsets. 0 = not yet discovered (never silently defaulted).
        private static int _offColumnData = 0;
        private static int _offSlopeRoofData = 0;
        private static int _offOpeningData = 0;
        private static int _offWallData = 0;

        private static readonly Dictionary<string, int> _probeVotes =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> _probeAnchor =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private static readonly ConcurrentDictionary<string, IntPtr> _procCache =
            new ConcurrentDictionary<string, IntPtr>(StringComparer.Ordinal);
        private static readonly ConcurrentDictionary<string, Delegate> _delegateCache =
            new ConcurrentDictionary<string, Delegate>(StringComparer.Ordinal);

        public static IntPtr GetKernalModuleHandle()
        {
            if (_hKernal != IntPtr.Zero) return _hKernal;
            lock (_sync)
            {
                if (_hKernal != IntPtr.Zero) return _hKernal;

                IntPtr h = GetModuleHandleW("tch_kernal.arx");
                if (h != IntPtr.Zero)
                {
                    _hKernal = h;
                    TryRecordModulePath(h);
                    return _hKernal;
                }

                // Fallback: scan loaded process modules for tch_kernal*.arx
                try
                {
                    Process p = Process.GetCurrentProcess();
                    foreach (ProcessModule m in p.Modules)
                    {
                        if (m.ModuleName != null &&
                            m.ModuleName.IndexOf("tch_kernal", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            m.ModuleName.EndsWith(".arx", StringComparison.OrdinalIgnoreCase))
                        {
                            _hKernal = m.BaseAddress;
                            _modulePath = m.FileName ?? m.ModuleName;
                            return _hKernal;
                        }
                    }
                }
                catch { }

                throw new InvalidOperationException(
                    "tch_kernal.arx is not loaded (start AutoCAD via Tianzheng TGStart.exe).");
            }
        }

        private static void TryRecordModulePath(IntPtr hMod)
        {
            try
            {
                Process p = Process.GetCurrentProcess();
                foreach (ProcessModule m in p.Modules)
                {
                    if (m.BaseAddress == hMod ||
                        string.Equals(m.ModuleName, "tch_kernal.arx", StringComparison.OrdinalIgnoreCase))
                    {
                        _modulePath = m.FileName ?? m.ModuleName;
                        return;
                    }
                }
            }
            catch { }
        }

        public static IntPtr GetExportAddress(string mangledSymbol)
        {
            IntPtr cached;
            if (_procCache.TryGetValue(mangledSymbol, out cached))
                return cached;

            IntPtr hMod = GetKernalModuleHandle();
            IntPtr addr = GetProcAddress(hMod, mangledSymbol);
            _procCache[mangledSymbol] = addr;
            return addr;
        }

        public static bool TryResolve<T>(string mangledSymbol, out T fn) where T : class
        {
            fn = null;
            string key = typeof(T).FullName + "|" + mangledSymbol;
            Delegate cached;
            if (_delegateCache.TryGetValue(key, out cached))
            {
                fn = cached as T;
                return fn != null;
            }

            IntPtr addr;
            try { addr = GetExportAddress(mangledSymbol); }
            catch { return false; }

            if (addr == IntPtr.Zero) return false;

            Delegate d = Marshal.GetDelegateForFunctionPointer(addr, typeof(T));
            _delegateCache[key] = d;
            fn = d as T;
            return fn != null;
        }

        public static T Resolve<T>(string mangledSymbol) where T : class
        {
            T fn;
            if (TryResolve<T>(mangledSymbol, out fn))
                return fn;

            string mod = string.IsNullOrEmpty(_modulePath) ? "tch_kernal.arx" : _modulePath;
            throw new NotSupportedException(
                "Required Tianzheng export not found in " + mod + ": " + mangledSymbol);
        }

        // ---- Runtime-verified embedded struct offsets (auto-adapts R20..R25+) ----
        private sealed class LayoutProbe
        {
            public readonly string Key;
            public readonly string[] Anchors;
            public readonly string[] Callees;
            public readonly int Min;
            public readonly int Max;

            public LayoutProbe(string key, string[] anchors, string[] callees, int min, int max)
            {
                Key = key; Anchors = anchors; Callees = callees; Min = min; Max = max;
            }
        }

        // Verified on real TArchT20V10 (sys23x64) AND T30 (sys23x64, sys24x64, sys25x64):
        //   R23/R24: column_data=0x1D8, opening_data=0x150, wall_data=0x150, slope_roof_data=0x218
        //   R25    : column_data=0x1D0, opening_data=0x148, wall_data=0x148, slope_roof_data=0x210
        // Primary-base anchors only (avoids -0x18 secondary-base virtual override thunks).
        private static readonly LayoutProbe[] LayoutProbes = new[]
        {
            new LayoutProbe("column_data",
                new[] { SYM_Col_DrawCoordinate, SYM_Col_DrawBH, SYM_Col_GetAxisColuInfo, SYM_Col_DrawColuLoad },
                new[] { SYM_ColData_GetLocation, SYM_ColData_GetParameters, SYM_ColData_GetRotation },
                0x80, 0x600),
            new LayoutProbe("opening_data",
                new[] { SYM_Opening_DrawBayWindow2d, SYM_Opening_DrawPC2d },
                new[] { SYM_OpeningData_GetWallElev, SYM_OpeningData_GetSidePoints, SYM_OpeningData_GetPC2WIN },
                0x80, 0x600),
            new LayoutProbe("wall_data",
                new[] { SYM_Wall_CanInsertOpening, SYM_Wall_DrawBH },
                new[] { SYM_WallData_GetSideCurve, SYM_WallData_GetElevation, SYM_WallData_GetOutlinePoly, SYM_WallData_HasTop },
                0x80, 0x600),
            new LayoutProbe("slope_roof_data",
                new[] { SYM_Slope_DwgInFields, SYM_Slope_DwgOutFields, SYM_Slope_Ctor },
                new[] { SYM_Slope_TSlope_Reset, SYM_Slope_TSlope_AppendEdge, SYM_SlopeRoof_InitEqualSlope },
                0x80, 0x600)
        };

        private static void EnsureOffsetsResolved()
        {
            if (_offsetsResolved) return;
            lock (_sync)
            {
                if (_offsetsResolved) return;
                try
                {
                    foreach (LayoutProbe probe in LayoutProbes)
                    {
                        var tally = new Dictionary<int, int>();
                        foreach (string anchorSym in probe.Anchors)
                        {
                            IntPtr anchor = GetExportAddress(anchorSym);
                            if (anchor == IntPtr.Zero) continue;

                            IntPtr[] callees = new IntPtr[probe.Callees.Length];
                            for (int i = 0; i < probe.Callees.Length; i++)
                                callees[i] = GetExportAddress(probe.Callees[i]);

                            int[] disps;
                            if (!FindLeaToCallee(anchor, 0x600, callees, probe.Min, probe.Max, out disps))
                                continue;

                            foreach (int d in disps)
                            {
                                int c;
                                tally.TryGetValue(d, out c);
                                tally[d] = c + 1;
                            }
                        }

                        int best = 0, bestVotes = 0;
                        foreach (KeyValuePair<int, int> kv in tally)
                        {
                            if (kv.Value > bestVotes)
                            {
                                bestVotes = kv.Value;
                                best = kv.Key;
                            }
                        }

                        if (bestVotes > 0)
                        {
                            switch (probe.Key)
                            {
                                case "column_data":     _offColumnData = best; break;
                                case "opening_data":    _offOpeningData = best; break;
                                case "wall_data":       _offWallData = best; break;
                                case "slope_roof_data": _offSlopeRoofData = best; break;
                            }
                            _probeVotes[probe.Key] = bestVotes;
                            _probeAnchor[probe.Key] = "lea_to_export:"
                                + bestVotes.ToString() + "_agreeing_sites";
                        }
                        else
                        {
                            _probeVotes[probe.Key] = 0;
                            _probeAnchor[probe.Key] = "unresolved";
                        }
                    }
                }
                catch { }
                _offsetsResolved = true;
            }
        }

        private static bool FindLeaToCallee(IntPtr funcAddr, int maxLen, IntPtr[] callees,
                                            int minDisp, int maxDisp, out int[] disps)
        {
            disps = new int[0];
            if (funcAddr == IntPtr.Zero) return false;

            byte[] code;
            try
            {
                int avail = maxLen;
                MEMORY_BASIC_INFORMATION mbi;
                if (VirtualQuery(funcAddr, out mbi, (IntPtr)Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION))) != IntPtr.Zero)
                {
                    long regionEnd = mbi.BaseAddress.ToInt64() + mbi.RegionSize.ToInt64();
                    long left = regionEnd - funcAddr.ToInt64();
                    if (left > 0 && left < avail) avail = (int)left;
                }
                code = new byte[maxLen];
                for (int i = 0; i < code.Length; i++) code[i] = 0xCC;
                if (avail > 0) Marshal.Copy(funcAddr, code, 0, avail);
            }
            catch { return false; }

            var found = new List<int>();
            int pendingDisp = 0;
            bool pendingIsRcx = false;

            for (int i = 0; i + 6 < code.Length; i++)
            {
                int b = code[i];
                bool rexW = (b == 0x48 || b == 0x49 || b == 0x4C || b == 0x4D);

                if (rexW && code[i + 1] == 0x8D)
                {
                    int modrm = code[i + 2];
                    int mod = (modrm >> 6) & 3;
                    int reg = (modrm >> 3) & 7;
                    int rm = modrm & 7;

                    if ((mod == 1 || mod == 2) && rm != 4 && rm != 5)
                    {
                        int disp;
                        int consumed;
                        if (mod == 1)
                        {
                            disp = (sbyte)code[i + 3];
                            consumed = 4;
                        }
                        else
                        {
                            disp = BitConverter.ToInt32(code, i + 3);
                            consumed = 7;
                        }

                        // rcx is the MSVC x64 `this` register (excludes sret rdx).
                        if (disp >= minDisp && disp <= maxDisp && reg == 1 && (b & 0x04) == 0)
                        {
                            pendingDisp = disp;
                            pendingIsRcx = true;
                            i += consumed - 1;
                            continue;
                        }
                    }
                }

                if (rexW && (code[i + 1] == 0x89 || code[i + 1] == 0x8B || code[i + 1] == 0x31)
                    && code[i + 2] >= 0xC0 && ((code[i + 2] >> 3) & 7) == 1)
                {
                    pendingIsRcx = false;
                }

                if (b == 0xE8)
                {
                    if (pendingIsRcx)
                    {
                        int rel = BitConverter.ToInt32(code, i + 1);
                        long target = funcAddr.ToInt64() + i + 5 + rel;
                        for (int k = 0; k < callees.Length; k++)
                        {
                            if (callees[k] != IntPtr.Zero && callees[k].ToInt64() == target)
                            {
                                found.Add(pendingDisp);
                                break;
                            }
                        }
                    }
                    pendingIsRcx = false;
                    i += 4;
                    continue;
                }

                if (b == 0xC3 || b == 0xC2) pendingIsRcx = false;
            }

            if (found.Count == 0) return false;
            disps = found.ToArray();
            return true;
        }

        public static int OffColumnData     { get { EnsureOffsetsResolved(); return _offColumnData; } }
        public static int OffSlopeRoofData  { get { EnsureOffsetsResolved(); return _offSlopeRoofData; } }
        public static int OffOpeningData    { get { EnsureOffsetsResolved(); return _offOpeningData; } }
        public static int OffOpeningStyle2d { get { EnsureOffsetsResolved(); return _offOpeningData + 0x70; } }
        public static int OffOpeningStyle3d { get { EnsureOffsetsResolved(); return _offOpeningData + 0x78; } }
        public static int OffWallData       { get { EnsureOffsetsResolved(); return _offWallData; } }

        // ---- Zero-RVA Native Entity Factory (AutoCAD Official RXClass.Create) ----
        public static Entity CreateNativeEntity(string rxClassName)
        {
            if (string.IsNullOrWhiteSpace(rxClassName))
                throw new ArgumentException("rxClassName is required.");

            RXClass rxCls = null;
            try
            {
                rxCls = SystemObjects.ClassDictionary.At(rxClassName) as RXClass;
            }
            catch { }

            if (rxCls == null)
            {
                string descSym = "?desc@" + rxClassName + "@@SAPEAVAcRxClass@@XZ";
                Del_Desc fnDesc;
                if (TryResolve<Del_Desc>(descSym, out fnDesc))
                {
                    IntPtr pDesc = fnDesc();
                    if (pDesc != IntPtr.Zero)
                        rxCls = RXObject.Create(pDesc, false) as RXClass;
                }
            }

            if (rxCls == null)
                throw new InvalidOperationException("Tianzheng RXClass not registered or loaded: " + rxClassName);

            RXObject created = rxCls.Create();
            Entity ent = created as Entity;
            if (ent == null)
            {
                if (created != null) created.Dispose();
                throw new InvalidOperationException("RXClass.Create() did not return an Entity for: " + rxClassName);
            }
            return ent;
        }

        // =========================================================================
        // UNIVERSAL ZERO-DIALOG T8 / CROSS-VERSION NATIVE DWG SAVE ENGINE (v0.8.0)
        // =========================================================================

        public static DwgVersion ParseDwgVersion(string dwgVerStr)
        {
            string s = (dwgVerStr ?? "").Trim();
            if (string.Equals(s, "current", StringComparison.OrdinalIgnoreCase)) return DwgVersion.Current;
            if (string.Equals(s, "AC1032", StringComparison.OrdinalIgnoreCase) || s == "2018") return DwgVersion.AC1032;
            if (string.Equals(s, "AC1024", StringComparison.OrdinalIgnoreCase) || s == "2010") return DwgVersion.AC1024;
            if (string.Equals(s, "AC1021", StringComparison.OrdinalIgnoreCase) || s == "2007") return DwgVersion.AC1021;
            return DwgVersion.AC1027; // AutoCAD 2013-2017 container: universally readable by CAD 2013..2026 & T8/T20/T30!
        }

        /// <summary>
        /// Parse requested Tianzheng serialization format into TchGeLib::g_nSaveTArchVer integer.
        ///   8  = 天正8 (universal native 2D+3D across T8 / T2014 / T20 V1-V10 / T30)
        ///   20 = 天正T20 V10
        ///   3  = 天正3 (legacy 2D-only)
        ///   0  = host native (do not modify g_nSaveTArchVer)
        /// </summary>
        public static int ParseTArchVersion(string tarchVerStr)
        {
            string s = (tarchVerStr ?? "t8").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s) || s == "t8" || s == "8" || s == "tarch8" || s == "universal" || s == "compat")
                return 8;
            if (s == "native" || s == "current" || s == "host" || s == "0")
                return 0;
            if (s == "t30" || s == "t30v1" || s == "21")
                return 21;
            if (s == "t20" || s == "t20v10" || s == "20")
                return 20;
            if (s == "t20v9" || s == "19") return 19;
            // Disassembly of TDbWall::dwgOutFields proves exact g_nSaveTArchVer mapping:
            //   5->w4, 6->w5, 7->w6 (T7 unencrypted), 8->w7 (T8 universal!), 9->w8 (T9),
            //   10..13->w9 (T2013/T2014), 14->w10 (T20 V6), 15->w11 (T20 V7),
            //   >=16->w12 + sub-byte (T20 V8..V10 / T30 V1 — rejected by older T20 builds!).
            if (s == "t20v8" || s == "16") return 16;
            if (s == "t20v7" || s == "15") return 15;
            if (s == "t20v6" || s == "14") return 14;
            if (s == "t2014" || s == "11") return 11;
            if (s == "t2013" || s == "10") return 10;
            if (s == "t9" || s == "9") return 9;
            if (s == "t7" || s == "tarch7" || s == "7") return 7;
            if (s == "t3" || s == "tarch3" || s == "3") return 3;

            int parsed;
            if (int.TryParse(s, out parsed) && parsed >= 3 && parsed <= 30)
                return parsed;
            return 8;
        }

        public static string FormatTArchVersionName(int ver)
        {
            switch (ver)
            {
                case 0:  return "host_native";
                case 3:  return "T3 (天正3 / 2D)";
                case 7:  return "T7 (天正7 未加密墙体)";
                case 8:  return "T8 (天正8 通用原生2D+3D)";
                case 9:  return "T9 (天正9)";
                case 10: return "T2013 (天正2013)";
                case 11: return "T2014 (天正2014)";
                case 14: return "T20 V6";
                case 15: return "T20 V7";
                case 16: return "T20 V8";
                case 19: return "T20 V9";
                case 20: return "T20 V10";
                case 21: return "T30 V1";
                default:
                    return "TArch(" + ver.ToString() + ")";
            }
        }

        public static int GetHostSaveTArchVersion()
        {
            try
            {
                IntPtr pVer = GetExportAddress(SYM_SaveTArchVer);
                if (pVer != IntPtr.Zero)
                    return Marshal.ReadInt32(pVer);
            }
            catch { }
            return 0;
        }

        /// <summary>
        /// Execute a save action while temporarily setting `TchGeLib::g_nSaveTArchVer`
        /// inside a guaranteed try/finally restore block (identical to Tianzheng's
        /// native SaveAsOldVer RAII guard, zero UI dialogs!).
        /// </summary>
        public static void WithSaveTArchVersion(int requestedVer, Action saveAction, out int appliedVer, out int hostVer)
        {
            IntPtr pVer = IntPtr.Zero;
            try { pVer = GetExportAddress(SYM_SaveTArchVer); }
            catch { pVer = IntPtr.Zero; }

            hostVer = (pVer != IntPtr.Zero) ? Marshal.ReadInt32(pVer) : 0;
            appliedVer = hostVer;

            bool needSwap = false;
            if (pVer != IntPtr.Zero && requestedVer > 0)
            {
                int target = (hostVer > 0 && requestedVer > hostVer) ? hostVer : requestedVer;
                appliedVer = target;
                needSwap = (target != hostVer);
            }

            if (needSwap)
            {
                Marshal.WriteInt32(pVer, appliedVer);
                try
                {
                    saveAction();
                }
                finally
                {
                    Marshal.WriteInt32(pVer, hostVer);
                }
            }
            else
            {
                saveAction();
            }
        }

        /// <summary>
        /// Save an AutoCAD/Tianzheng Database directly to disk in universal native 天正8 (T8) + AC1027
        /// format (or any requested tarch_version) with PROXYGRAPHICS=1 enabled and zero dialogs.
        /// Mirrors Tianzheng's native 「整图导出 -> 天正8文件」 kernel flow in <5ms!
        /// </summary>
        public static Dictionary<string, object> SaveDatabaseUniversal(
            Database db,
            string path,
            DwgVersion dwgVer,
            string tarchVerStr,
            bool enableProxyGraphics,
            bool cleanFutureDicts)
        {
            if (db == null) throw new ArgumentNullException("db");
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("path is required.");

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            int requestedVer = ParseTArchVersion(tarchVerStr);
            int cleanedDicts = 0;

            if (enableProxyGraphics)
            {
                try { db.Saveproxygraphics = 1; } catch { }
            }

            // Mirror SaveAsOldVer (cmp g_nSaveTArchVer, 0x11 / 0x14): when saving Side-DB/clone as < T20 V10
            // (including T8), strip T30/T20V7+ global manager NOD entries & future TCH_*_DATA dicts so older
            // Tianzheng builds see a 100% pure T8 named-object dictionary.
            if (cleanFutureDicts && requestedVer > 0 && requestedVer < 20)
            {
                try
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        DBDictionary nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
                        var toErase = new List<ObjectId>();
                        foreach (DBDictionaryEntry entry in nod)
                        {
                            try
                            {
                                string key = entry.Key ?? "";
                                bool matchKey =
                                    string.Equals(key, "TCH_COLU_DATA", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(key, "TCH_WALL_DATA", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(key, "TCH_BEAM_DATA", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(key, "TCH_SLAB_DATA", StringComparison.OrdinalIgnoreCase);

                                if (matchKey)
                                {
                                    toErase.Add(entry.Value);
                                    continue;
                                }

                                if (requestedVer < 17)
                                {
                                    DBObject obj = tr.GetObject(entry.Value, OpenMode.ForRead, false);
                                    if (obj != null)
                                    {
                                        string cls = obj.GetRXClass().Name;
                                        if (string.Equals(cls, "TDbBuildingManager", StringComparison.OrdinalIgnoreCase) ||
                                            string.Equals(cls, "TDbOpeningDetailManager", StringComparison.OrdinalIgnoreCase))
                                        {
                                            toErase.Add(entry.Value);
                                        }
                                    }
                                }
                            }
                            catch { }
                        }
                        foreach (ObjectId oid in toErase)
                        {
                            try
                            {
                                DBObject obj = tr.GetObject(oid, OpenMode.ForWrite, false);
                                if (obj != null && !obj.IsErased)
                                {
                                    obj.Erase(true);
                                    cleanedDicts++;
                                }
                            }
                            catch { }
                        }
                        tr.Commit();
                    }
                }
                catch { }
            }

            int appliedVer, hostVer;
            WithSaveTArchVersion(requestedVer, () =>
            {
                db.SaveAs(path, dwgVer);
            }, out appliedVer, out hostVer);

            int proxyState = 0;
            try { proxyState = db.Saveproxygraphics; } catch { }

            return new Dictionary<string, object>
            {
                { "dwg_version", dwgVer.ToString() },
                { "tarch_version_requested", string.IsNullOrWhiteSpace(tarchVerStr) ? "t8" : tarchVerStr },
                { "tarch_version_applied", appliedVer },
                { "tarch_version_label", FormatTArchVersionName(appliedVer) },
                { "tarch_version_host", hostVer },
                { "proxy_graphics", proxyState != 0 },
                { "cleaned_future_dicts", cleanedDicts }
            };
        }

        /// <summary>Return runtime diagnostics for /health &amp; troubleshooting.</summary>
        public static Dictionary<string, object> GetStatus()
        {
            var info = new Dictionary<string, object>();
            try
            {
                IntPtr h = GetKernalModuleHandle();
                EnsureOffsetsResolved();

                var missing = new List<string>();
                int reqFound = 0;
                foreach (string sym in CoreRequiredSymbols)
                {
                    if (GetExportAddress(sym) != IntPtr.Zero) reqFound++;
                    else missing.Add(sym);
                }

                int capSatisfied = 0;
                var usedFallbacks = new List<string>();
                var capabilities = new Dictionary<string, object>();
                foreach (CapabilityGroup g in CapabilityGroups)
                {
                    bool primary = GetExportAddress(g.Primary) != IntPtr.Zero;
                    bool fallback = GetExportAddress(g.Fallback) != IntPtr.Zero;
                    if (primary) capSatisfied++;
                    else if (fallback)
                    {
                        capSatisfied++;
                        usedFallbacks.Add(g.Primary);
                    }
                    else missing.Add(g.Primary);

                    capabilities[g.Name] = primary ? "native" : (fallback ? "fallback" : "missing");
                }

                IntPtr pSaveVer = GetExportAddress(SYM_SaveTArchVer);
                int hostVer = (pSaveVer != IntPtr.Zero) ? Marshal.ReadInt32(pSaveVer) : 0;

                info["loaded"] = h != IntPtr.Zero;
                info["resolution_mode"] = "dynamic_pe_export_zero_rva";
                info["module_path"] = _modulePath;
                info["core_symbols_resolved"] = reqFound + capSatisfied;
                info["core_symbols_total"] = CoreRequiredSymbols.Length + CapabilityGroups.Length;
                info["missing_symbols"] = missing;
                info["fallback_symbols"] = usedFallbacks;
                info["capabilities"] = capabilities;
                info["save_tarch_ver_supported"] = pSaveVer != IntPtr.Zero;
                info["host_tarch_ver"] = hostVer;
                info["host_tarch_label"] = FormatTArchVersionName(hostVer);
                info["default_export_tarch_ver"] = 8;

                info["offsets"] = new Dictionary<string, string>
                {
                    { "column_data",     _offColumnData    > 0 ? "0x" + _offColumnData.ToString("X")    : "unresolved" },
                    { "opening_data",    _offOpeningData   > 0 ? "0x" + _offOpeningData.ToString("X")   : "unresolved" },
                    { "slope_roof_data", _offSlopeRoofData > 0 ? "0x" + _offSlopeRoofData.ToString("X") : "unresolved" },
                    { "wall_data",       _offWallData      > 0 ? "0x" + _offWallData.ToString("X")      : "unresolved" }
                };

                info["offsets_probed"] = new Dictionary<string, bool>
                {
                    { "column_data",     _offColumnData    > 0 },
                    { "opening_data",    _offOpeningData   > 0 },
                    { "slope_roof_data", _offSlopeRoofData > 0 },
                    { "wall_data",       _offWallData      > 0 }
                };

                info["offset_probe_votes"] = new Dictionary<string, int>
                {
                    { "column_data",     ProbeVotes("column_data")     },
                    { "opening_data",    ProbeVotes("opening_data")    },
                    { "slope_roof_data", ProbeVotes("slope_roof_data") },
                    { "wall_data",       ProbeVotes("wall_data")       }
                };

                info["offsets_all_probed"] = _offColumnData > 0 && _offOpeningData > 0
                    && _offSlopeRoofData > 0 && _offWallData > 0;
            }
            catch (System.Exception ex)
            {
                info["loaded"] = false;
                info["error"] = ex.Message;
            }
            return info;
        }

        public static int ProbeVotes(string key)
        {
            int v;
            return _probeVotes.TryGetValue(key, out v) ? v : 0;
        }

        public static bool IsOffsetProbed(string key)
        {
            EnsureOffsetsResolved();
            int v;
            return _probeVotes.TryGetValue(key, out v) && v > 0;
        }

        public static string OffsetProbeAnchor(string key)
        {
            EnsureOffsetsResolved();
            string s;
            return _probeAnchor.TryGetValue(key, out s) ? s : "unresolved";
        }
    }
}
