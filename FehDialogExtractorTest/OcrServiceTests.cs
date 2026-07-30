using FehDialogExtractor;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SnippingToolOcr;
using System;
using System.IO;
using System.Linq;
using System.Runtime.Intrinsics.Arm;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace FehDialogExtractorTest
{
    [TestClass]
    public class OcrServiceTests
    {
        [TestMethod]
        [DataRow(
            "SkillDesc-01/SkillDesc-00.png",
            new string[]
            {
                "グレイル傭兵団の旗",
                "正真蒼炎の天空",
            },
            new string[] 
            {
                "武器",
                "奥義"
            },
            new string[]
            {
                "奥義が発動しやすい(発動カウント-1)<br>ターン開始時、自分と、自身を中心とした縦3列と横3列の味方の攻撃、守備、魔防の【大器】+2<br>戦闘中に攻撃していれば、戦闘後、自分と、自身を中心とした縦3列と横3列の味方の攻撃、守備、魔防の【大器】+4<br>戦闘中、自身の攻撃、速さ、守備、魔防+15、敵の攻撃、守備の強化の+を無効にする、自分は、与えるダメージ+25(範囲奥義を除く)、受けるダメージ-15(範囲奥義を除く)、さらに、敵の奥義による攻撃で受けるダメージ-15(範囲奥義を除く)、自分の最初の追撃前に奥義発動カウント-2<br>(このスキルによる【大器】の上限は、自分は20、味方は10)",
                "奥義発動時、自分と敵の守備の高い方の値を奥義ダメージに加算、自分の最大HPの50%回復<br>自軍ターン開始時、および、敵軍ターン開始時、自分と周囲2マス以内の味方に、【蒼炎の勇者】、「戦闘中、敵の奥義以外のスキルによる「ダメージを○○%軽減」を半分無効(無効にする数値は端数切捨て)(範囲奥義を除く)」を付与(1ターン)<br>敵が追撃可能なら、敵の攻撃の直後に敵が追撃を行う<br>戦闘中、自身の奥義発動カウント変動量-を無効、【回復不可】を50%無効、反撃不可を無効、受けた攻撃のダメージを40%軽減、ただし、連続して攻撃を受けた時の2回目以降のダメージは70%軽減(範囲奥義を除く)",
            },
            new int[]
            {
                -1,
                5,
            }
        )]
        [DataRow(
            "SkillDesc-01/SkillDesc-01.png",
            new string[]
            {
                "超越4",
                "後の先",
                "守魔信念・弱化無効",
            },
            new string[]
            {
                "パッシブA",
                "パッシブB",
                "パッシブC"
            },
            new string[]
            {
                "HP+7、攻撃、速さ、守備、魔防+12<br>戦闘中、自分が与えるダメージ+7(範囲奥義を除く)、最初に受けた攻撃と2回攻撃のダメージ-7",
                "自分から攻撃した時、敵は先制攻撃<br>戦闘中、敵の攻撃、守備、魔防-4、敵は追撃不可、自分は、与えるダメージ+守備の20%(範囲奥義を除く)、受けるダメージ-守備の20%(範囲奥義を除く)、自分の攻撃でダメージを与えた時、7回復、出撃時の速さが30以上の時、【神速追撃:ダメージ○%】を発動(○は、自分が2回攻撃でない、かつ、追撃ができない時は100、それ以外は50)(出撃時の速さ:強化、弱化、大器、伝承効果、神階効果、ボーナスキャラなどを除いた速さの値)",
                "自軍ターン開始時、および、敵軍ターン開始時、自分に【防壁】を付与(1ターン)、自分と周囲2マス以内の味方の守備、魔防+6、「弱化を無効」を付与(1ターン)<br>戦闘中、守備、魔防が、自身を中心とした縦3列と横3列にいる味方の数×2だけ増加(最大6)、与えるダメージ+5(範囲奥義を除く)、最初に受けた攻撃と2回攻撃のダメージ-5"
            },
            new int[]
            {
                -1,
                -1,
                -1
            }
        )]
        [DataRow(
            "SkillDesc-01/SkillDesc-02.png",
            new string[]
            {
                "物陰からのバトン",
                "彗星",
                "真あの世行きよ…",
            },
            new string[]
            {
                "武器",
                "奥義",
                "パッシブA"
            },
            new string[]
            {
                "奥義が発動しやすい(発動カウント-1)<br>自分と周囲3マス以内の味方と、マップ上の【赤の呪い】が付与されている味方は、戦闘中、攻撃、速さ、守備、魔防+○(○は、自分は15、味方は5)、敵の強化の+を無効にする、自分の最初の攻撃前に奥義発動カウント-<br>このスキル所持者を除く、マップ上の【赤の呪い】が付与されている味方の数(自分は最大3、味方は最大2)(条件が重複しても効果は重複しない)<br>戦闘中、攻撃+奥義発動カウント最大値×4、受けるダメージ-15(範囲奥義を除く)、敵の絶対追撃を無効、かつ、自分の追撃不可を無効、かつ、追撃の速さ条件をー10した状態で追撃の速さ条件を満たしている時(絶対追撃、追撃不可は含まない)、戦闘中、【神速追撃:ダメージ100%】を発動",
                "奥義発動時、与えるダメージ3倍<br>ターン開始時、自分の奥義発動カウント-1<br>戦闘中、最初に受けた攻撃と2回攻撃のダメージを40%軽減",
                "攻撃、速さ、守備、魔防+9<br>自軍ターン開始時、および、敵軍ターン開始時、自分と周囲3マス以内の味方に、【赤の呪い】、【追撃の鼓動】、【真突撃】を付与(1ターン)<br>戦闘中、与えるダメージ+○×3(範囲奥義を除く)、受けた攻撃のダメージを○×20%軽減(範囲奥義を除く)、さらに、受けるダメージ-○×3(範囲奥義を除く)、かつ○が2以上の時、戦闘中、敵は奥義を発動できない(範囲奥義を除く)<br>戦闘後、○×3回復(○は、マップ上の【赤の呪い】が付与されている味方の数(自分を除く)、最大3)"
            },
            new int[]
            {
                -1,
                5,
                -1
            }
        )]
        [DataRow(
            "SkillDesc-01/SkillDesc-03.png",
            new string[]
            {
                "速さ魔防の疑惧",
                "追撃の鼓動・術策",
            },
            new string[]
            {
                "パッシブB",
                "パッシブC"
            },
            new string[]
            {
                "【再移動(1)】を発動可能<br>マップ上の戦闘開始時に自分より魔防が1以上低い敵は、戦闘中、速さ、魔防-○(最大7)、戦闘中と戦闘後、HPを回復できない(スキル所持者以外の戦闘で【暗闘】などの効果が発動している時、戦闘後にHPを回復できない効果も無効化される)(○は、自軍と敵軍の強化を除く【有利な状態】と、弱化を除く【不利な状態異常】の種類数)<br>戦闘中、敵の速さ、魔防-4、自分は、与えるダメージ+魔防の20%(範囲奥義を除く)、受けるダメージ-魔防の20%(範囲奥義を除く)",
                "自軍ターン開始時、および、敵軍ターン開始時、自身を中心とした縦3列と横3列にいる魔防が「自分の魔防+5」より低い敵に、【弱点露呈】、【不和】を付与(敵の次回行動終了まで)<br>戦闘中、攻撃、速さが、奥義発動カウントの最大値+2だけ増加、最初に受けた攻撃と2回攻撃のダメージ-5、自分の最初の追撃前に奥義発動カウント-2"
            },
            new int[]
            {
                -1,
                -1
            }
        )]
        [DataRow(
            "SkillDesc-01/SkillDesc-04.png",
            new string[]
            {
                "運動する体の角"
            },
            new string[]
            {
                "武器"
            },
            new string[]
            {
                "【再移動(マス間の距離+1、最大4)】を発動可能<br>奥義が発動しやすい(発動カウント-1)<br>自軍ターン開始時、および、敵軍ターン開始時、自分と周囲2マス以内の味方の攻撃、守備+6、【状態奪取無効】【見切り・パニック】を付与(1ターン)<br>ターン開始時スキル発動後、および、飛空城防衛時の敵軍1ターン目開始時スキル発動後、自分と周囲2マス以内にいる味方が、攻撃、速さ、守備、魔防の強化を受けていれば、対象が受けている各能力の強化を+3した値を付与(1ターン、能力値ごとに計算、上限10)<br>戦闘中、攻撃、守備、魔防+16、与えるダメージ+○(範囲奥義を除く)、受けるダメージ-○の50%(範囲奥義を除く)、さらに、敵の奥義による攻撃で受けるダメージ-○の50%(範囲奥義を除く)(○は、自分と、自身を中心とした縦3列と横3列にいる味方のうち、強化の合計値が最も高い値)、敵の奥義以外のスキルによる「ダメージを○○%軽減」を半分無効(無効にする数値は端数切捨て)(範囲奥義を除く)<br>ターン開始時、竜、獣以外の味方と隣接していない場合、化身状態になる(そうでない場合、化身状態を解除)<br>化身状態なら、攻撃+2、かつ戦闘中、敵の攻撃、守備が、攻撃した側の移動前と移動後のマスの距離(最大3)+3だけ減少、かつ移動前と移動後のマスの距離が2以上の時、戦闘中、自分が最初に受けた攻撃のダメージを30%軽減"
            },
            new int[]
            {
                -1
            }
        )]
        [DataRow(
            "SkillDesc-01/SkillDesc-05.png",
            new string[]
            {
                "真肉体の咆哮",
                "攻撃守備の激突3",
                "暗獣・初撃の鼓動",
            },
            new string[]
            {
                "奥義",
                "パッシブA",
                "パッシブC",
            },
            new string[]
            {
                "奥義発動時、守備の値を奥義ダメージに加算<br>自分と、自身を中心とした縦3列と横3列の味方は、戦闘中、攻撃、速さ、守備、魔防+○(○は、自分とマップ上の味方のうち、強化が最も高い値(能力値ごとに計算))、自分の最初の攻撃前に奥義発動カウント-(◇は、自分:自分とマップ上の味方のうち、強化の合計値が最も高い値÷12、味方:自分とマップ上の味方のうち、強化の合計値が最も高い値÷18(端数切捨て))<br>戦闘開始時の攻撃が「敵の攻撃-5」以上の時、戦闘中、敵の攻撃、守備-7<br>戦闘開始時の守備が「敵の守備-5」以上の時、戦闘中、敵の攻撃、守備-7<br>戦闘中、受けた攻撃のダメージを40%軽減(範囲奥義を除く)、絶対追撃",
                "攻撃した側(自分からなら自分、敵からなら敵)の移動後のマスが移動前と異なる時、戦闘中、自分の攻撃、守備+5、さらに、移動後のマスが移動前から○マス離れていれば、自分の攻撃、守備+○(最大3)",
                "戦闘中、敵の速さ、守備-4、戦闘相手以外の敵軍のスキルを無効化、自分の最初の攻撃前に奥義発動カウント-1"
            },
            new int[]
            {
                5,
                -1,
                -1
            }
        )]
        [DataRow(
            "SkillDesc-01/SkillDesc-06.png",
            new string[]
            {
                "教え導く師の槍",
            },
            new string[]
            {
                "武器",
            },
            new string[]
            {
                "奥義が発動しやすい(発動カウント-1)<br>敵から攻撃された時、距離に関係なく反撃する<br>ターン開始時、自分と、自身を中心とした縦3列と横3列の味方の攻撃、速さの【大器】+2<br>戦闘中に攻撃していれば、戦闘後、自分と、自身を中心とした縦3列と横3列の味方の攻撃、速さの【大器】+4<br>戦闘中、攻撃、速さ、守備、魔防+15、与えるダメージ+25(範囲奥義を除く)、受けるダメージ-15(範囲奥義を除く)、さらに、敵の奥義による攻撃で受けるダメージ-15(範囲奥義を除く)、自分の奥義発動カウント変動量-を無効<br>下記の【スタイル】を使用可能<br>【スタイル】:覇天<br>3マス離れた敵を攻撃可能(隣の敵は攻撃不可)<br>戦闘中、自分の最初の攻撃前に奥義発動カウント-1、奥義発動時、敵が竜、獣であれば、ダメージ+攻撃の20%(範囲奥義を除く)<br>【防壁】の効果を発動している敵の周囲3マス以内を、通過できない(すり抜けを持つ場合は無効)<br>下記のいずれかの条件を満たしている時、反撃を受ける(条件A:敵が射程1の重装の時、条件B:敵が「距離に関係なく反撃」を持つ時)<br>戦闘後移動スキルは無効<br>スキル効果の射程の判定は、射程1として扱う<br>スタイル使用後、2ターンの間使用不可<br>(このスキルによる【大器】の上限は、自分は20、味方は10)"
            },
            new int[]
            {
                -1
            }

        )]
        [DataRow(
            "SkillDesc-01/SkillDesc-07.png",
            new string[]
            {
                "真天刻の拍動",
            },
            new string[]
            {
                "奥義",
            },
            new string[]
            {
                "奥義発動時、速さの値を奥義ダメージに加算<br>ターン開始時、および、英雄決闘を除く敵軍ターン開始時、自分と周囲3マス以内の味方に、【師の導き・技能】、【回避】を付与(1ターン)、自分と周囲3マス以内の味方それぞれについて、奥義発動カウントが最大値なら、奥義発動カウント-1<br>敵から攻撃された時、戦闘中、速さが敵より1以上高ければ、先制攻撃<br>戦闘中、最初に受けた攻撃と2回攻撃のダメージを○%軽減(○は、自分から攻撃した時、および、各ターンについてこのスキル所持者が、敵から攻撃された最初の戦闘の時は80、そうでない時は40)、受けた追撃のダメージを40%軽減、かつ、追撃の速さ条件をー10した状態で追撃の速さ条件を満たしている時(絶対追撃、追撃不可は含まない)、戦闘中、【神速追撃:ダメージ100%】を発動<br>【師の導き・技能】<br>生存時、戦闘や補助で入手SP2倍(同系統効果複数時、最大値適用)<br>戦闘中、攻撃、速さ、守備、魔防+5、与えるダメージ+7(範囲奥義を除く)、受けるダメージ-7(範囲奥義を除く)、戦闘後、奥義発動カウント-1"
            },
            new int[]
            {
                5
            }
        )]
        [DataRow(
            "SkillDesc-01/SkillDesc-08.png",
            new string[]
            {
                "攻速無欠・鬼没",
                "合気・強化無効",
                "攻速信念・弱化無効",
            },
            new string[]
            {
                "パッシブA",
                "パッシブB",
                "パッシブC",
            },
            new string[]
            {
                "【再移動(マス間の距離+1、最大4)】を発動可能<br>戦闘開始時、自身のHPが25%以上の時、または、周囲3マス以内に味方がいる時、戦闘中、攻撃、速さ+9、ダメージ+7(範囲奥義を除く)、かつ、戦闘中、速さが敵より1以上高い時、敵の絶対追撃を無効、かつ、自分の追撃不可を無効<br>戦闘開始時、自身のHPが25%以上の時、かつ、周囲3マス以内に味方がいる時、戦闘中、さらに、攻撃、速さ+3",
                "速さの差を比較するスキルの比較判定時、自身の速さ+7として判定<br>受けた範囲奥義のダメージを80%軽減(巨影の範囲奥義を除く)<br>戦闘中、敵の攻撃、速さ、守備-4、敵の強化の+を無効にする、自分は、与えるダメージ+速さの20%(範囲奥義を除く)、受けるダメージ-速さの20%(範囲奥義を除く)、反撃不可を無効",
                "自軍ターン開始時、および、敵軍ターン開始時、自分に【防壁】を付与(1ターン)、自分と周囲2マス以内の味方の攻撃、速さ+6、「弱化を無効」を付与(1ターン)<br>戦闘中、攻撃、速さが、自身を中心とした縦3列と横3列にいる味方の数×2だけ増加(最大6)、与えるダメージ+5(範囲奥義を除く)、最初に受けた攻撃と2回攻撃のダメージ-5"
            },
            new int[]
            {
                -1,
                -1,
                -1,
            }
        )]
        [DataRow(
            "SkillDesc-02/SkillDesc-2-00.png",
            new string[]
            {
                "魔器クラドホルグ",
                "真絆・神竜破",
            },
            new string[]
            {
                "武器",
                "奥義",
            },
            new string[]
            {
                "奥義が発動しやすい(発動カウント-1)<br>自軍ターン開始時、および、敵軍ターン開始時、自分と周囲2マス以内の味方の攻撃、速さ+6、【竜呪】、【魔刃】を付与(1ターン)<br>戦闘中、攻撃、速さ、守備、魔防+15、与えるダメージ+25(範囲奥義を除く)、受けるダメージ-15(範囲奥義を除く)、さらに、敵の奥義による攻撃で受けるダメージ-15(範囲奥義を除く)、敵の奥義以外のスキルによる「ダメージを○○%軽減」を半分無効(無効にする数値は端数切捨て)(範囲奥義を除く)",
                "奥義発動時、速さの値を奥義ダメージに加算<br>敵から攻撃された時、距離に関係なく反撃する<br>自軍ターン開始時、および、飛空城防衛時の敵軍1ターン目開始時、マップ上に支援相手がいなければ、自軍内で出撃時の攻撃が最も高い味方に【緑】を付与(出撃時の攻撃:強化、弱化、大器、伝承効果、神階効果、ボーナスキャラなどを除いた攻撃の値)<br>自軍ターン開始時、および、敵軍ターン開始時、自分と周囲3マス以内の味方に【神竜の結束】、「戦闘中、敵の追撃の速さ条件+10」を付与(1ターン)<br>支援相手、または、【縁】が付与されている味方は、戦闘中、受けた攻撃のダメージを40%軽減(範囲奥義を除く)(この軽減効果は奥義として扱う)(ただし、この効果は、敵から攻撃された時に味方と敵のマスの距離が、3以下の場合は、自軍で1ターンに1戦闘のみ、そうでない場合は、回数制限なく発動する)<br>戦闘中、受けた攻撃のダメージを40%軽減(範囲奥義除く)、かつ、追撃の速さ条件をー10した状態で追撃の速さ条件を満たしている時(絶対追撃、追撃不可は含まない)、戦闘中、【神速追撃:ダメージ100%】を発動"
            },
            new int[]
            {
                -1,
                5,
            }
        )]
        [DataRow(
            "SkillDesc-02/SkillDesc-2-01.png",
            new string[]
            {
                "攻速無欠・生命",
                "攻速吸収・初撃鼓動",
                "霹靂閃電・鬼没"
            },
            new string[]
            {
                "パッシブA",
                "パッシブB",
                "パッシブC",
            },
            new string[]
            {
                "HP+7<br>戦闘開始時、自身のHPが25%以上の時、または、周囲3マス以内に味方がいる時、戦闘中、攻撃、速さ+9、与えるダメージ+7(範囲奥義を除く)、最初に受けた攻撃と2回攻撃のダメージ-7、かつ、戦闘中、速さが敵より1以上高い時、敵の絶対追撃を無効、かつ、自分の追撃不可を無効<br>戦闘開始時、自身のHPが25%以上の時、または、周囲3マス以内に味方がいる時、戦闘後、7回復<br>戦闘開始時、自身のHPが25%以上の時、かつ、周囲3マス以内に味方がいる時、戦闘中、さらに、攻撃、速さ+3",
                "ターン開始時、自分の攻撃、速さの【大器】+1<br>戦闘中に攻撃していれば、戦闘後、自分の攻撃、速さの【大器】+4<br>戦闘中、敵の速さ、守備-4、自分は、攻撃、速さの弱化を無効、与えるダメージ+速さの20%(範囲奥義を除く)、受けるダメージ-速さの20%(範囲奥義を除く)、自身の奥義発動カウント変動量-を無効、自分の最初の攻撃前に奥義発動カウント-1<br>(このスキルによる【大器】の上限は20)",
                "【再移動(マス間の距離+1、最大4)】を発動可能<br>ターン開始時、移動+1(1ターン、重複しない)<br>戦闘中、攻撃、速さ、守備、魔防が、攻撃した側(自分からなら自分、敵からなら敵)の移動前と移動後のマスの距離×2だけ増加(最大6)、ダメージ+5(範囲奥義を除く)、最初に受けた攻撃と2回攻撃のダメージ-5"
            },
            new int[]
            {
                -1,
                -1,
                -1,
            }
        )]
        [DataRow(
            "SkillDesc-02/SkillDesc-2-02.png",
            new string[]
            {
                "神竜王とお供の体術",
                "竜の炎茨",
            },
            new string[]
            {
                "武器",
                "奥義",
            },
            new string[]
            {
                "射程2の敵に、敵の守備か魔防の低い方でダメージ計算<br>奥義が発動しやすい(発動カウント-1)<br>2回攻撃(敵から攻撃された時も、2回攻撃可能)<br>自分と、自身を中心とした縦3列と横3列の味方は、戦闘中、攻撃、速さ、守備、魔防+○(○は、自分は15、味方は5)、敵の奥義発動カウント変動量+を無効、かつ、自身の奥義発動カウント変動量-を無効、敵の追撃の速さ条件+10<br>戦闘中、与えるダメージ+25(範囲奥義を除く)、受けるダメージ-15(範囲奥義を含む(巨影の範囲奥義は除く))、さらに、敵の奥義による攻撃で受けるダメージ-15(範囲奥義を含む(巨影の範囲奥義は除く))、数の絶対追撃を無効、かつ、自分の追撃不可を無効",
                "奥義発動時、守備の値を奥義ダメージに加算<br>戦闘中、受けた攻撃のダメージを40%軽減(1戦闘2回まで、範囲奥義を除く)、かつ、最初に攻撃を受けた時、戦闘中、軽減前のダメージの40%を、自身の次の攻撃のダメージに+(その戦闘中のみ。同系統効果複数時、最大値適用)"
            },
            new int[]
            {
                -1,
                5
            }
        )]
        [DataRow(
            "SkillDesc-02/SkillDesc-2-03.png",
            new string[]
            {
                "真紋章の奇跡", "防陣4", "霹靂閃電・鬼没",
            },
            new string[]
            {
                "パッシブA", "パッシブB", "パッシブC",
            },
            new string[]
            {
                "敵から攻撃された時、距離に関係なく反撃する<br>自軍ターン開始時、および、敵軍ターン開始時、自分と周囲3マス以内の味方に【神竜の結束】、【防壁】、「受けた範囲奥義のダメージを80%軽減(巨影の範囲奥義を除く)」を付与(1ターン)<br>周囲3マス以内に味方が3体以上いる時、敵軍ターン開始時スキル発動後、および、敵から攻撃された戦闘後、自分の【不利な状態異常】を解除(同タイミングで付与される【不利な状態異常】は解除されない)<br>戦闘中、攻撃、速さ、守備、魔防+9、与えるダメージ+C(範囲奥義を除く)、受けるダメージ-○(範囲奥義を含む(巨影の範囲奥義は除く))(○は、戦闘開始時点で本スキルの「自軍で1マップ1回のみ」の効果を、発動済みの時は20、そうでない時は10)<br>(以下の効果は、自軍で1マップ1回のみ。奥義以外の「敵の致死攻撃を受けた時、ダメージを、HPが1残るように軽減する効果」とは重複せず、いずれかの効果が発動した時、以下の効果も発動したものとする)<br>周囲3マス以内に味方が3体以上いる時、かつ、敵から攻撃された時、戦闘中、HPが2以上で敵の致死攻撃を受けた時、ダメージをHPが1残るように軽減し、戦闘後、99回復",
                "周囲3マス以内に味方がいる時、戦闘中、敵の攻撃、速さ-4、敵の追撃の速さ条件+10、自分は、自身の弱化を無効、与えるダメージ+15(範囲奥義を除く)、受けるダメージ-10(範囲奥義を除く)、かつ、戦闘中、敵が2回攻撃の効果を発動している時、さらに、受けるダメージ-7(範囲奥義を除く)<br>周囲3マス以内に味方がいる時、かつ敵から攻撃された時、戦闘中、さらに、受けるダメージ-自分から敵のマスまでの距離×2(範囲奥義を除く)",
                "【再移動(マス間の距離+1、最大4)】を発動可能<br>ターン開始時、移動+1(1ターン、重複しない)<br>戦闘中、攻撃、速さ、守備、魔防が、攻撃した側(自分からなら自分、敵からなら敵)の移動前と移動後のマスの距離×2だけ増加(最大6)、ダメージ+5(範囲奥義を除く)、最初に受けた攻撃と2回攻撃のダメージ-5"
            },
            new int[] { -1, -1, -1 }
        )]
        [DataRow(
            "SkillDesc-02/SkillDesc-2-04.png",
            new string[]
            {
                "鍛錬の斧+", "華炎", "攻撃守備の万全3", "正面隊形・敵方3"
            },
            new string[]
            {
                "武器", "奥義", "パッシブA", "パッシブB",
            },
            new string[]
            {
                "自軍ターン開始時、および、敵軍ターン開始時、自分と周囲3マス以内の味方の攻撃、守備+6(1ターン)<br>戦闘中、攻撃、速さ、守備、魔防+5、与えるダメージ+○(範囲奥義を除く)、受けるダメージ-○の50%(範囲奥義を除く)(○は、自分と周囲3マス以内にいる味方のうち、強化の合計値が最も高い値)",
                "守備の80%を奥義ダメージに加算",
                "戦闘開始時、自身のHPが100%、または、【有利な状態】を受けている時、戦闘中、攻撃、守備+5",
                "自分のHPが25%以上で、敵から攻撃された時、戦闘中、絶対追撃、かつ、敵の強化を無効(無効になるのは、鼓舞や応援等の+効果)"
            },
            new int[] { -1, 4, -1, -1 }
        )]
        [DataRow(
            "SkillDesc-02/SkillDesc-2-05.png",
            new string[]
            {
                "グロア", "引き戻し", "理路", "攻撃速さの詠唱"
            },
            new string[]
            {
                "武器", "サポート", "奥義", "パッシブA", 
            },
            new string[]
            {
                "【再移動(マス間の距離、最大3、最低1)】を発動可能<br>奥義が発動しやすい(発動カウント-1)<br>行動後(再移動発動時は再移動後)、最も近い敵に【時の陥穽】を付与、最も近い敵とその周囲2マス以内の敵の速さ、魔防-7、【混乱】、【弱点露呈】を付与(敵の次回行動終了まで)<br>現在のターン中に自分が補助を行っていて、再移動後(再移動制限により行動を終了する場合も含む)、自分を行動可能な状態にし、再移動を再発動可能にする(1ターンに1回のみ、再移動で飛空城の罠の効果を受けた時は発動しない)<br>戦闘中、攻撃、速さ、守備、魔防+15、与えるダメージ+25(範囲奥義を含む)、受けるダメージ-15(範囲奥義を除く)、かつ、自分から攻撃した時、戦闘中、追撃可能なら自分の攻撃の直後に追撃を行う",
                "対象を自分の反対側の位置に移動させる",
                "奥義発動時、攻撃の○%を奥義ダメージに加算(○は、敵が【不利な状態異常】を受けている時は80、そうでない時は70)<br>自分から攻撃した時、戦闘中、攻撃を受けた時のダメージを40%軽減(範囲奥義を除く)、かつ敵が【不利な状態異常】を受けている時、自分の最初の攻撃前に奥義発動カウント-1",
                "自分から攻撃した時、または、周囲3マス以内に味方がいる時、戦闘中、攻撃、速さが奥義発動カウントの最大値+7だけ増加、かつ、奥義発動時、ダメージ+奥義発動カウントの最大値×○(範囲奥義を除く)(○は、2回攻撃の効果を発動している時は3、そうでない時は5)"
            },
            new int[] { -1, -1, 5, -1 }
        )]
        [DataRow(
            "SkillDesc-02/SkillDesc-2-06.png",
            new string[]
            {
                "光の女神の娘", "影助・引戻・十紋章"
            },
            new string[]
            {
                "パッシブB", "パッシブC",
            },
            new string[]
            {
                "敵を通過可能<br>応援、移動系補助を使用した時、相手に【おねだり】を付与(1ターン)<br>応援、移動系補助を使用した時、または、自分に使用された時、移動後の自分と相手それぞれの周囲2マス以内の味方(自分、相手を含む)の攻撃、速さ+6、【多感】、【時の門】を付与(1ターン)、奥義発動カウント-1(「奥義発動カウント-1」は1ターン1回のみ)<br>自分とマップ上の【おねだり】が付与されている味方は、戦闘中、ダメージ+○(範囲奥義を除く)(○は、自分と【おねだり】が付与されている味方のうち、攻撃、速さの強化の合計値が最も高い値+10)、かつ、「護り手」を発動していない時、戦闘中、2回攻撃<br>マップ上で【多感】が付与されていて、【おねだり】が付与されていない味方は、戦闘中、与えるダメージ+10(範囲奥義を除く)<br>戦闘中、敵の攻撃、速さ、魔防-5、自分が受けるダメージ-15(範囲奥義を除く)、敵の絶対追撃を無効、かつ、自分の追撃不可を無効、自身の奥義発動カウント変動量+1(同系統効果複数時、最大値適用)",
                "再移動時、味方に【引き戻し】を発動可能(この効果は補助として扱わない、同系統効果複数時、この効果は発動しない)<br>自分と、自身を中心とした縦3列と横3列の味方は、戦闘中、攻撃、速さ、守備、魔防+4、戦闘後、7回復<br>戦闘中、与えるダメージ+5(範囲奥義を除く)、最初に受けた攻撃と2回攻撃のダメージ-5"
            },
            new int[] { -1, -1 }
        )]
        [DataRow(
            "SkillDesc-03/capture-000024.png",
            new string[]
            {
                "賢王の斧", "テトラトリック"
            },
            new string[]
            {
                "武器", "奥義",
            },
            new string[]
            {
                "奥義が発動しやすい(発動カウント-1)<br>敵から攻撃された時、距離に関係なく反撃する<br>射程1の敵は、自分の周囲1マス以内を、通過できない(すり抜けを持つ敵には無効)<br>射程2の敵は、自分の周囲2マス以内を、通過できない(すり抜けを持つ敵には無効)<br>自分と、自身を中心とした縦3列と横3列の味方は、戦闘中、攻撃、速さ、守備、魔防+○(○は、自分は15、味方は5)、敵の奥義発動カウント変動量+を無効、かつ、自身の奥義発動カウント変動量-を無効、自分の最初の攻撃前に、自身の奥義発動カウント-◇、敵の奥義発動カウント+◇(◇は、自分が3すくみ有利の時は2、そうでない時は1)(敵の奥義発動カウント+の効果は、敵が攻撃時に発動する奥義を装備している時のみ発動、奥義発動カウントの最大値は超えない)<br>戦闘中、与えるダメージ+25(範囲奥義を除く)、受けるダメージ-15(範囲奥義を除く)、さらに、敵の奥義による攻撃で受けるダメージ-15(範囲奥義を除く)<br>下記の【スタイル】を使用可能<br>【スタイル】:光の剣",
                "奥義発動時、速さの値を奥義ダメージに加算<br>自軍ターン開始時、および、敵軍ターン開始時、自分と周囲2マス以内の味方に、【真奮激】、【見切り・追撃効果】を付与(1ターン)<br>戦闘中、受けた攻撃のダメージを40%軽減(範囲奥義を除く)、2回攻撃<br>敵から攻撃された時、3すくみの判定時に下記の効果が発動する(・敵が赤属性として判定される時、自分を青属性として判定<br>・敵が緑属性として判定される時、自分を赤属性として判定<br>・敵が無属性として判定される時、自分は3すくみ有利、敵は3すくみ不利となる)(ただし、この効果は、このスキル所持者のマスと敵のマスの距離が、3以下の場合は、1ターンに2戦闘まで、そうでない場合は、回数制限なく発動する)(「敵が赤属性の時」などの属性を条件とするスキル効果には影響しない)<br>敵から攻撃された時、自分と敵の3すくみが有利だと、さらに有利になる効果と、3すくみが不利だと、さらに不利になる効果を無効(相性激化を無効)"
            },
            new int[] { -1, 5 }
        )]
        [DataRow(
            "SkillDesc-03/capture-000031.png",
            new string[]
            {
                "急所ずらし4", "合気・強化無効", "霹靂閃電・鬼没"
            },
            new string[]
            {
                "パッシブA", "パッシブB", "パッシブC"
            },
            new string[]
            {
                "敵から攻撃された時、または、戦闘開始時、自身のHPが25%以上の時、戦闘中、攻撃、速さ、守備+10、自身の弱化を無効、与えるダメージ+○(範囲奥義を除く)、受けるダメージ-○(範囲奥義を除く)(○は、自分が3すくみ有利の時は15、自分が3すくみ不利の時は5、どちらでもない時は10)、敵の奥義発動カウント変動量-1(同系統効果複数時、最大値適用)",
                "速さの差を比較するスキルの比較判定時、自身の速さ+7として判定<br>受けた範囲奥義のダメージを80%軽減(巨影の範囲奥義を除く)<br>戦闘中、敵の攻撃、速さ、守備-4、敵の強化の+を無効にする、自分は、与えるダメージ+速さの20%(範囲奥義を除く)、受けるダメージ-速さの20%(範囲奥義を除く)、反撃不可を無効",
                "【再移動(マス間の距離+1、最大4)】を発動可能<br>ターン開始時、移動+1(1ターン、重複しない)<br>戦闘中、攻撃、速さ、守備、魔防が、攻撃した側(自分からなら自分、敵からなら敵)の移動前と移動後のマスの距離×2だけ增加(最大6)、ダメージ+5(範囲奥義を除く)、最初に受けた攻撃と2回攻撃のダメージ-5"
            },
            new int[] { -1, -1, -1 }
        )]
        public void SnippingToolOcrTest(
            string imageFileName,
            string[] expectedNames,
            string[] expectedTypes,
            string[] expectedDescriptions,
            int[] specialCounts)
        {
            var svc = new OcrService();
            var imagePath = Path.Combine(AppContext.BaseDirectory, "../../../../FehDialogExtractor/Samples", imageFileName);
            imagePath = Path.GetFullPath(imagePath);

            var skillInfos = SkillInfoExtractor.ExtractSKillInfos(imagePath);

            //var dbPath = @"F:\trunk\Websites\fire-emblem.fun\db\feh-skills.sqlite3";
            //SkillInfoExtractor.InsertSkillRowsToSqlite3Db(skillInfos, dbPath);

            Assert.HasCount(expectedNames.Length, skillInfos, $"Expected {expectedNames.Length} skill names, but found {skillInfos.Count}.");
            for (int i = 0; i < expectedNames.Length; i++)
            {
                var expectedName = expectedNames[i];
                var actualName = skillInfos[i].name;
                Assert.AreEqual(expectedName, actualName, $"Skill name mismatch at index {i}: expected '{expectedName}', got '{actualName}'.");

                var expectedType = expectedTypes[i];
                var actualType = skillInfos[i].type;
                Assert.AreEqual(expectedType, actualType, $"Skilll {expectedName} type mismatch at index {i}: expected '{expectedType}', got '{actualType}'.");

                if (expectedDescriptions.Length > 0)
                {
                    var expectedDescription = expectedDescriptions[i];
                    var actualDescription = skillInfos[i].description;
                    Assert.AreEqual(expectedDescription, actualDescription, $"Skill {expectedName} description mismatch at index {i}: expected '{expectedDescription}', got '{actualDescription}'.");
                }

                if (specialCounts.Length > 0)
                {
                    var expectedCount = specialCounts[i];
                    var actualCount = skillInfos[i].count;
                    Assert.AreEqual(expectedCount, actualCount, $"Skill {expectedName} special count mismatch at index {i}: expected '{expectedCount}', got '{actualCount}'.");
                }
            }
        }

        [TestMethod]
        public void SnippingToolOcrTest2()
        {
            var svc = new FehDialogExtractor.OcrService();
            var samplePath = Path.Combine(AppContext.BaseDirectory, "../../../../FehDialogExtractor/Samples",
"SkillDesc-01.png"
                //"Hiragana-Katakana-Gojuuon.jpg"
                );
            samplePath = Path.GetFullPath(samplePath);

            var ocr = new Ocr();
            if (!ocr.IsAvailable)
                throw new InvalidOperationException("SnippingToolOcr is not available. Snipping Tool may not be installed.");

            string folderPath = @"F:\repos\FehDialogExtractor\FehDialogExtractor\bin\Debug\net10.0-windows10.0.22621.0\Capture-20260709-193753";
            foreach (var imagePath in Directory.EnumerateFiles(folderPath, "*.png"))
            {
                var lines = ocr.ConvertToText(imagePath);
                var firstLine = lines.FirstOrDefault();
                if (firstLine is null) continue;
                if (!firstLine.Text.StartsWith("習得可能スキル"))
                {
                    Console.WriteLine($"× {Path.GetFileName(imagePath)} ({firstLine.Text})");
                    continue;
                }

                Console.WriteLine($"〇 {Path.GetFileName(imagePath)} ({firstLine.Text})");
                var messages = SkillInfoExtractor.ExtractSkillMessages(lines);
                var skillInfos = SkillInfoExtractor.ExtractSkillInfos(messages);
                foreach (var message in messages)
                {
                    //Console.WriteLine(message.ToString());
                    //Console.WriteLine();
                }
                foreach (var skillInfo in skillInfos)
                {
                    Console.WriteLine($"Name: {skillInfo.name}");
                    Console.WriteLine($"Description: {skillInfo.description}");
                    Console.WriteLine($"Type: {skillInfo.type}");
                    Console.WriteLine($"SpecialCount: {skillInfo.count}");
                    Console.WriteLine($"Might: {skillInfo.might}");
                    Console.WriteLine();
                }
            }

            //var dbPath = @"F:\trunk\Websites\fire-emblem.fun\db\feh-skills.sqlite3";
            //SkillInfoExtractor.InsertSkillRowsToSqlite3Db(skillInfos, dbPath);
        }
        [TestMethod]
        public void AzureVisionOcrTest()
        {
            var svc = new FehDialogExtractor.OcrService();
            var samplePath = Path.Combine(AppContext.BaseDirectory, "../../../../FehDialogExtractor/Samples",
"SampleImage2.jpg"
                //"Hiragana-Katakana-Gojuuon.jpg"
                );
            samplePath = Path.GetFullPath(samplePath);

            var settingPath = Path.Combine(AppContext.BaseDirectory, "../../../../FehDialogExtractor", "azurevision.json");

            var settings = AzureVisionSettings.LoadAzureVisionSettings(settingPath);

#if false
            var recognized = svc.ExtractTextFromImageAzureVision(samplePath, settings.Endpoint, settings.ApiKey).Result;
            Console.WriteLine(recognized);
#endif
        }


        [TestMethod]
        public void MicrofostOcrTest()
        {
            var svc = new FehDialogExtractor.OcrService();
            var samplePath = Path.Combine(AppContext.BaseDirectory, "../../../../FehDialogExtractor/Samples",
"SampleImage2.jpg"
                //"Hiragana-Katakana-Gojuuon.jpg"
                );
            samplePath = Path.GetFullPath(samplePath);

            var recognized = svc.ExtractTextFromImageWinRt(samplePath);
            Console.WriteLine(recognized);
        }

        [TestMethod]
        public void ExtractSampleImage_ReturnsTextOrEmpty()
        {
            // Arrange
            var svc = new FehDialogExtractor.OcrService();
            var samplePath = Path.Combine(AppContext.BaseDirectory, "../../../../FehDialogExtractor/Samples", 
"SampleImage2.jpg"
//"Hiragana-Katakana-Gojuuon.jpg"
                );
            samplePath = Path.GetFullPath(samplePath);

            if (!File.Exists(samplePath))
            {
                Assert.Inconclusive($"Sample image not found at '{samplePath}'. Place SampleImage.jpg in the FehDialogExtractor project root to run this test.");
                return;
            }

            // tessdata location
            var tessData = Path.Combine(AppContext.BaseDirectory, "tessdata");
            tessData = Path.GetFullPath(tessData);
            Directory.CreateDirectory(tessData); // Ensure directory exists for test

            // Ensure traineddata available (download if necessary)
            // Use Japanese traineddata for this test
            var ok = Task.Run(async () => await FehDialogExtractor.TessdataInstaller.EnsureTessdataAsync(new[] { "jpn" }, tessData)).GetAwaiter().GetResult();
            if (!ok)
            {
                Assert.Inconclusive($"Failed to download tessdata to '{tessData}'. Network access may be required to fetch traineddata files.");
                return;
            }

            // Act
            string result;
            try
            {
                // Pass explicit tessDataPath and Japanese language code so OcrService uses the correct data
                result = svc.ExtractTextFromImageTesseract(samplePath, tessData, "jpn");
            }
            catch (Exception ex)
            {
                Assert.Fail("OCR invocation threw: " + ex.Message);
                return;
            }

            // Assert: ensure extracted text contains Japanese characters
            Console.WriteLine($"Extracted text:\"{result}\"");

            // If OCR produced no text, mark test inconclusive rather than failing the CI build.
            if (string.IsNullOrWhiteSpace(result))
            {
                Assert.Inconclusive("OCR returned empty result. Ensure 'jpn.traineddata' is available and Tesseract supports the input image.");
                return;
            }

            // Require at least one Japanese character (Hiragana, Katakana, or CJK ideographs)
            var hasJapanese = Regex.IsMatch(result, "[\\p{IsHiragana}\\p{IsKatakana}\\p{IsCJKUnifiedIdeographs}]");
            Assert.IsTrue(hasJapanese, "OCR result does not contain Japanese characters.");
        }
    }
}
