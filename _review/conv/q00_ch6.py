Q=[]
def q(id,stem,opts,fig=None,optfig=None,src=""):
    Q.append(dict(id=id,stem=stem,options=opts,figure=fig,optionFigures=optfig,source=src))
q("中_ch6+實習+11+B","關於場效電晶體放大器，下列敘述何者正確？",
 ["為了提高共源極（Common Source）放大器的電流增益，故在源極電阻旁並聯一個旁路電容",
  "共汲極（Common Drain）放大器具有高輸入阻抗、低輸出阻抗的特性，且輸入與輸出信號為同相位",
  "共閘極（Common Gate）放大器具有低輸入阻抗、高輸出阻抗的特性，且輸入與輸出信號相位相反",
  "共源極（Common Source）放大器具有高輸入阻抗的特性，且輸入與輸出信號為同相位"],src="[6-4][110統測]")
q("中_ch6+實習+4+D","在一N通道增強型MOSFET共源極放大電路中，如果所用的電晶體臨界電壓V<sub>T</sub> = 2伏特（V），導電參數K = 1 mA/V<sup>2</sup>，下列敘述何者正確？",
 ["若是V<sub>GS</sub> < 2 V，則此電晶體將工作於歐姆區（三極體區），此時沒有通道可以導通電流",
  "此電晶體的汲極電流（I<sub>D</sub>）是以電洞作為主要載子，並由閘源間電壓（V<sub>GS</sub>）控制此電流大小",
  "在MOSFET放大器實驗中，閘極電流（I<sub>G</sub>）大於汲極電流（I<sub>D</sub>）是正常現象",
  "此放大電路工作在飽和區時，汲極電流可由閘源間電壓（V<sub>GS</sub>）控制。當V<sub>GS</sub>等於3伏特時，汲極電流（I<sub>D</sub>）為1毫安培（mA）"],src="[6-3][103統測]")
q("中_ch6+實習+6+C","下列有關場效電晶體放大器之敘述何者錯誤？",
 ["共源極（CS）放大器輸入阻抗大，適合輸入電壓訊號","共閘極（CG）放大器輸入阻抗小，適合輸入電流訊號",
  "共汲極（CD）放大器輸出與輸入電壓訊號同相，適合作電壓放大器","共汲極（CD）放大器輸入阻抗大，適合輸入電壓訊號"],src="[6-4][105統測]")
q("中_ch6+實習+8+C","實驗中一增強型MOSFET操作在飽和區，閘-源極電壓（V<sub>GS</sub>）與臨界電壓（V<sub>T</sub>）之差為1V時，汲極電流為2mA。若改變V<sub>GS</sub>電壓與V<sub>T</sub>之差為1.2V，而MOSFET仍操作在飽和區，則此時的汲極電流變為多少？",
 ["2mA","2.4mA","2.88mA","3.46mA"],src="[6-3][108統測]")
q("中_ch6+最新+1+B","一個P通道增強型MOSFET的臨界電壓V<sub>t</sub> = −0.5 V，若量得各極對此電路的參考點之電壓分別為閘極電壓V<sub>G</sub> = 0 V，汲極電壓V<sub>D</sub> = 3.0 V及源極電壓V<sub>S</sub> = 3.3 V，則可判斷它操作在哪一區？",
 ["截止區","歐姆區","飽和區","崩潰區"],src="[6-3][111統測]")
q("中_ch6+最新+4+A","下列有關電晶體之敘述，何者正確？",
 ["P通道MOSFET之汲極為P型半導體，源極亦為P型半導體","N通道MOSFET之汲極為N型半導體，源極為P型半導體",
  "增強型MOSFET已預置通道於汲、源極間，閘極不加電壓時汲、源極為導通狀態","BJT與FET電晶體之結構均含P型半導體與N型半導體，均為雙載子傳導元件"],src="[6-1][113統測]")
q("中_ch6+最新+7+D","下列有關MOSFET之敘述，何者正確？",
 ["D-MOSFET，閘源極間未加V<sub>GS</sub>電壓時，汲源極間無法導通","P通道E-MOSFET，閘源極間須加正電壓，才可使汲源極間導通",
  "E-MOSFET，閘源極間須加逆偏電壓，才可關閉汲源極間導通電流","N通道MOSFET之基體（substrate）為P型基體"],src="[6-3][114統測]")
q("中_ch6+模擬實習+4+A","使用三用電表R×1k檔測量D-MOSFET元件的三支腳，若三用電表的黑棒固定接某腳，而紅棒分別接其餘兩腳時，皆可得低電阻，反之將黑棒、紅棒對調，則指針不偏轉，則可判斷此元件為何種通道型式？又測得低電阻時，黑棒所接為何極？",
 ["N通道，閘極","P通道，閘極","N通道，源極","P通道，源極"],src="[6-2]")
q("中_ch6+模擬電子+2+D","有一個P通道增強型MOSFET，其臨限電壓V<sub>t</sub> = −2 V，假使其閘極（gate）接地而源極（source）接至+5V，欲使此元件操作在飽和區（saturation），則汲極（drain）之最高電壓為何？",
 ["7V","5V","3V","2V"],src="[6-3]")
q("中_ch6+歷屆+1+D","MOSFET元件之結構如圖(1)所示，若此元件為增強型N通道MOSFET，則如圖(1)中甲區與乙區分別為何種型式半導體？若要形成通道，V<sub>GS</sub>之條件為何？",
 ["甲區：n<sup>+</sup>型，乙區：n型，V<sub>GS</sub> > V<sub>T</sub>（臨界電壓）> 0","甲區：n<sup>+</sup>型，乙區：p型，V<sub>GS</sub> < V<sub>T</sub>（臨界電壓）< 0",
  "甲區：p<sup>+</sup>型，乙區：n型，V<sub>GS</sub> > V<sub>T</sub>（臨界電壓）> 0","甲區：n<sup>+</sup>型，乙區：p型，V<sub>GS</sub> > V<sub>T</sub>（臨界電壓）> 0"],fig=[2],src="[6-1][統測]")
q("中_ch6+歷屆+12+C","增強型MOSFET的結構因素會造成臨界電壓V<sub>T</sub>值的變化，請問以下何者對其影響最大？",
 ["金屬導電層厚度","半導體層的厚度","二氧化矽的厚度","金屬導電層的材質"],src="[6-1][102統測]")
q("中_ch6+歷屆+19+B","關於FET與BJT電晶體的比較，下列何者錯誤？",
 ["FET的輸入阻抗較BJT高","FET的增益與頻寬的乘積較BJT大","FET的熱穩定性較BJT好","MOSFET比BJT較適合應用於超大型積體電路中"],src="[6-1][106統測]")
q("中_ch6+歷屆+2+D","如圖(2)所示之電路符號為下列何種元件？",
 ["JFET","P通道空乏型MOSFET","N通道空乏型MOSFET","N通道增強型MOSFET"],fig=[1,2],src="[6-1][統測]")
q("中_ch6+歷屆+20+C","如圖(10)所示電路，其中Q<sub>1</sub>與Q<sub>2</sub>的臨界電壓（threshold voltage）分別為1V與−1V。當V<sub>i</sub> = 0 V時，Q<sub>1</sub>、Q<sub>2</sub>的工作狀態為何？",
 ["Q<sub>1</sub>與Q<sub>2</sub>皆工作在歐姆區","Q<sub>1</sub>與Q<sub>2</sub>皆工作在截止區","Q<sub>1</sub>工作在截止區、Q<sub>2</sub>工作在歐姆區","Q<sub>1</sub>工作在歐姆區、Q<sub>2</sub>工作在截止區"],fig=[3],src="[6-4][106統測]")
q("中_ch6+歷屆+22+B","如圖(12)所示之MOSFET電晶體電路，該電晶體之臨界電壓（threshold voltage）V<sub>t</sub> = 4 V，參數K = 0.5 mA/V<sup>2</sup>，電路操作於飽和區工作點之I<sub>D</sub> = 2 mA，則此工作點之V<sub>GS</sub>為何？",
 ["8V","6V","4V","2V"],fig=[2],src="[6-4][107統測]")
q("中_ch6+歷屆+23+B","如圖(13)所示之增強型MOSFET電路，其臨界電壓（threshold voltage）V<sub>T</sub> = 2.25 V，參數K = 0.8 mA/V<sup>2</sup>，V<sub>DD</sub> = 15 V，R<sub>G1</sub> = 900 kΩ，R<sub>G2</sub> = 300 kΩ，R<sub>D</sub> = 3.3 kΩ，則V<sub>DS</sub>約為何？",
 ["10.14V","9.06V","7.56V","4.12V"],fig=[0],src="[6-4][108統測]")
q("中_ch6+歷屆+25+A","如圖(14)所示之MOSFET電路，MOSFET之臨界電壓（threshold voltage）V<sub>T</sub> = 1.8 V，參數K = 1.2 mA/V<sup>2</sup>，已選擇適當之R<sub>D</sub>使電路操作於飽和區且I<sub>D</sub> = 10.8 mA，則R<sub>G1</sub>應調整為何？",
 ["150kΩ","180kΩ","210kΩ","250kΩ"],fig=[2],src="[6-4][109統測]")
q("中_ch6+歷屆+26+D","如圖(15)所示電路，MOSFET之臨界電壓V<sub>T</sub> = 2 V，參數K = 1.2 mA/V<sup>2</sup>，則電壓V<sub>DS</sub>約為何？",
 ["4.6V","5.8V","6.3V","7.2V"],fig=[1],src="[6-4][110統測]")
q("中_ch6+歷屆+3+C","下列關於MOSFET的敘述，何者為錯誤？",
 ["MOSFET有空乏型及增強型兩種型式","MOSFET有N通道及P通道兩種","MOSFET是電流控制元件","MOSFET之閘極與源極間直流電阻很大"],src="[6-1][統測]")
q("中_ch6+歷屆+4+C","下列敘述何者錯誤？",
 ["FET具高輸入阻抗","FET的源極與汲極可以對調使用","FET增益與頻帶寬之乘積大於BJT","FET受輻射的影響較BJT小"],src="[6-1][統測]")
q("中_ch6+歷屆+5+D","如圖(3)所示之電路，若MOSFET之臨限電壓（threshold voltage）為2V，閘源極間電壓V<sub>GS</sub> = 4 V時之汲極電流I<sub>D(on)</sub> = 20 mA，則此電路之汲源極間電壓V<sub>DS</sub>及汲極電流I<sub>D</sub>約為何？",
 ["3.4V，18.4mA","4.3V，18.4mA","4.5V，15.3mA","5.4V，15.3mA"],fig=[1],src="[6-4][統測]")
q("中_ch6+歷屆+6+A","下列關於FET共汲極放大電路之敘述，何者正確？",
 ["又稱為源極隨耦器","電壓增益甚高","輸出訊號與輸入訊號相位相反","電流增益低於1"],src="[6-1][統測]")
q("中_ch6+歷屆+7+B","某一N通道D-MOSFET的汲極飽和電流I<sub>DSS</sub> = 16 mA，汲極電流I<sub>D</sub> = 4 mA。若截止電壓（cutoff voltage）V<sub>GS(off)</sub>為−3V，則閘源極電壓V<sub>GS</sub>為何？",
 ["−2.5V","−1.5V","1.5V","2.5V"],src="[6-3][統測]")
q("中_ch6+歷屆+8+D","如圖(4)所示之電路，MOSFET之臨限電壓（threshold voltage）為2V，閘源極電壓V<sub>GS</sub> = 4 V時之汲極電流I<sub>D(on)</sub> = 1 mA，若汲源極電壓V<sub>DS</sub> = 6 V，則電阻R<sub>D</sub>約為何？",
 ["2MΩ","1.5MΩ","2kΩ","1.5kΩ"],fig=[1],src="[6-4][統測]")
q("中_ch6+歷屆+9+D","如圖(5)所示，此曲線為下列何種FET的I<sub>D</sub> - V<sub>GS</sub>特性曲線？（V<sub>T</sub>為臨界電壓）",
 ["N通道JFET","N通道空乏型MOSFET","P通道增強型MOSFET","N通道增強型MOSFET"],fig=[2,3],src="[6-3][統測]")
q("易_ch6+實習+1+A","N通道增強型MOSFET之臨界電壓V<sub>T</sub> = 2 V，K = 0.25 mA/V<sup>2</sup>，當MOSFET導通且V<sub>GS</sub> = 4 V時，I<sub>D</sub>為多少？",
 ["1mA","2mA","3mA","4mA"],src="[6-3][統測]")
q("易_ch6+實習+10+D","如圖(1)所示之N通道MOSFET放大電路，V<sub>DD</sub> = 12 V，R<sub>D</sub> = 3 kΩ，R<sub>G1</sub> = 600 kΩ，MOSFET之參數K = 2 mA/V<sup>2</sup>，臨界電壓（threshold voltage）V<sub>T</sub> = 3.2 V，若設定工作點之V<sub>DS</sub> = 0.5V<sub>DD</sub>，則R<sub>G2</sub>應為何？",
 ["120kΩ","189kΩ","256kΩ","323kΩ"],fig=[2],src="[6-4][110統測]")
q("易_ch6+實習+2+C","有一空乏型MOSFET，其I<sub>DSS</sub> = 6 mA，V<sub>GS(off)</sub> = −6 V。請問當直流偏壓V<sub>GS</sub> = −3 V時，其汲極電流I<sub>D</sub>為何？",
 ["18mA","3mA","1.5mA","1mA"],src="[6-2][統測]")
q("易_ch6+實習+3+D","在一N通道增強型MOSFET共源極放大電路中，其中MOSFET之臨界電壓V<sub>T</sub> = 2 V，導電參數K = 2 mA/V<sup>2</sup>，若要使MOSFET工作於飽和區，以獲得汲極電流I<sub>D</sub> = 8 mA時，則V<sub>GS</sub>電壓為多少？",
 ["1V","2V","3V","4V"],src="[6-3][102統測]")
q("易_ch6+實習+5+B","某工作於飽和區之增強型N通道MOSFET，其臨界電壓V<sub>T</sub> = 4 V，當閘-源極間電壓V<sub>GS</sub> = 6 V時，汲極電流I<sub>D</sub> = 2 mA；則當I<sub>D</sub> = 8 mA時，其V<sub>GS</sub>應為何？",
 ["9V","8V","7V","5V"],src="[6-3][105統測]")
q("易_ch6+最新+2+A","有關BJT與場效電晶體（FET）元件之比較，下列敘述何者正確？",
 ["BJT為電流控制型，FET為電壓控制型","BJT之輸入阻抗較FET高","BJT之熱穩定度較FET高","BJT與FET皆屬於雙載子元件"],src="[6-1][112統測]")
q("易_ch6+最新+5+C","如圖(2)所示實驗電路，調整V<sub>G</sub>以控制閘源極間電壓V<sub>GS</sub>，調整V<sub>DD</sub>以操作汲源極間電壓V<sub>DS</sub>。若MOSFET之臨界電壓V<sub>t</sub> = 2.5 V，並使此MOSFET操作於飽和區，則下列狀況何者正確？",
 ["V<sub>GS</sub> = 5 V，V<sub>DS</sub> = 1 V","V<sub>GS</sub> = 4 V，V<sub>DS</sub> = 1.2 V","V<sub>GS</sub> = 3 V，V<sub>DS</sub> = 1.5 V","V<sub>GS</sub> = 2 V，V<sub>DS</sub> = 1.8 V"],fig=[3],src="[6-4][113統測]")
q("易_ch6+最新+8+A","如圖(4)所示電路，V<sub>DD</sub> = 12 V，MOSFET之夾止（pinch-off）電壓V<sub>P</sub> = −3 V，I<sub>DSS</sub> = 9 mA，工作點之I<sub>D</sub> = 1.44 mA，則電阻R<sub>G1</sub>約為何？",
 ["202.2kΩ","180.8kΩ","156.5kΩ","112.6kΩ"],fig=[2],src="[6-4][114統測]")
q("易_ch6+模擬實習+1+D","下列敘述何者錯誤？",
 ["MOSFET電晶體為單極性（unipolar）電晶體","BJT電晶體為雙極性（bipolar）電晶體","一般BJT電晶體的基極輸入阻抗比MOSFET電晶體閘極的輸入阻抗小","MOSFET電晶體為一種電流控制元件"],src="[6-1]")
q("易_ch6+模擬實習+2+D","圖(1)所示之電路符號為下列何種元件？",
 ["JFET","P通道空乏型MOSFET","N通道空乏型MOSFET","P通道增強型MOSFET"],fig=[4,5],src="[6-1]")
q("易_ch6+模擬實習+5+D","已知圖(3)中K<sub>1</sub> = ¼K<sub>2</sub>，而臨界電壓V<sub>T1</sub> = V<sub>T2</sub> = 2 V，試求直流電壓表顯示幾伏特？",
 ["3V","4V","5V","6V"],fig=[2],src="[6-4]")
q("易_ch6+模擬實習+6+C","使用三用電表測量圖(4)之D-MOSFET得到表(1)，由表中數據可知V<sub>P</sub>及I<sub>DSS</sub>為何？",
 ["V<sub>P</sub> = −2 V，I<sub>DSS</sub> = 8 mA","V<sub>P</sub> = −3 V，I<sub>DSS</sub> = 8 mA","V<sub>P</sub> = −2 V，I<sub>DSS</sub> = 10 mA","V<sub>P</sub> = −3 V，I<sub>DSS</sub> = 10 mA"],fig=[2,3,4,5],src="[6-4]")
q("易_ch6+模擬實習+7+A","如圖(5)所示，下列敘述何者錯誤？",
 ["輸出電壓與輸入電壓必定反相","該電路具有電壓放大作用","該電路的輸入阻抗小","該電路的輸出阻抗大"],fig=[4],src="[6-4]")
q("易_ch6+模擬實習+8+A","如圖(6)所示NMOS電路，已知臨界電壓（threshold voltage）V<sub>t</sub> = 1 V及導通常數（conduction parameter）K = 0.1 mA/V<sup>2</sup>，則下列該元件的敘述，何者正確？",
 ["工作於飽和區","工作於歐姆區（非飽和區）","工作於截止區","無法工作"],fig=[0],src="[6-4]")
q("易_ch6+模擬實習+9+A","如圖(7)所示的電路，若MOSFET之K = 1 mA/V<sup>2</sup>；界限電壓V<sub>T</sub> = 2 V，則V<sub>o</sub>之直流電壓為多少？",
 ["6.4V","7.4V","8.4V","9.4V"],fig=[1],src="[6-4]")
q("易_ch6+模擬電子+1+C","某N通道空乏型MOSFET的V<sub>GS</sub> = −2 V，I<sub>D</sub> = 4 mA；又V<sub>GS</sub> = −3 V，I<sub>D</sub> = 1 mA，試求該MOSFET的夾止電壓V<sub>P</sub>與汲源極飽和電流I<sub>DSS</sub>分別為何？",
 ["V<sub>P</sub> = −4 V、I<sub>DSS</sub> = 12 mA","V<sub>P</sub> = −3 V、I<sub>DSS</sub> = 12 mA","V<sub>P</sub> = −4 V、I<sub>DSS</sub> = 16 mA","V<sub>P</sub> = −3 V、I<sub>DSS</sub> = 16 mA"],src="[6-2]")
q("易_ch6+模擬電子+4+B","如圖(2)所示，MOSFET的夾止電壓V<sub>P</sub> = −4 V，飽和電流I<sub>DSS</sub> = 16 mA，若V<sub>GS</sub> = −2 V，則下列敘述何者正確？\n①R<sub>S</sub> = 500 Ω\n②R<sub>S</sub> = 1 kΩ\n③使MOSFET工作在飽和區的V<sub>DD</sub>最小值為12V\n④使MOSFET工作在飽和區的V<sub>DD</sub>最小值為15V",
 ["①④","①③","②③","②④"],fig=[2],src="[6-3]")
q("易_ch6+模擬電子+5+C","如圖(3)MOSFET偏壓電路，其夾止電壓V<sub>GS(off)</sub> = −4 V，飽和電流I<sub>DSS</sub> = 12 mA，若該電路已進入定電流區，則下列敘述何者正確？\n①V<sub>GS</sub> = −5 V　②I<sub>D</sub> = 0.75 mA\n③汲極電阻R<sub>D</sub>的最大值為20kΩ　④汲極電阻R<sub>D</sub>的最大值為25kΩ",
 ["①④","①③","②③","②④"],fig=[1],src="[6-3]")
q("易_ch6+模擬電子+6+D","如圖(4)所示，V<sub>DD</sub> = 15 V，V<sub>G</sub> = 5 V，V<sub>D</sub> = 11 V，I<sub>D</sub> = 4 mA，V<sub>P</sub> = −3 V，I<sub>DSS</sub> = 9 mA，且通過電阻R<sub>G1</sub>的電流為0.01mA，則下列何者正確？",
 ["R<sub>G1</sub> = 0.5 MΩ","R<sub>G2</sub> = 1 MΩ","R<sub>S</sub> = 2.5 kΩ","V<sub>DS</sub> = 5 V"],fig=[2],src="[6-4]")
q("易_ch6+模擬電子+7+B","圖(5)中若V<sub>DD</sub> = 16 V、R<sub>S</sub> = 0.6 kΩ、R<sub>D</sub> = 2 kΩ、I<sub>DSS</sub> = 20 mA且V<sub>P</sub> = −6 V，則下列何者正確？",
 ["I<sub>D</sub> = 4 mA","V<sub>GS</sub> = −3 V","V<sub>DG</sub> = 8 V","V<sub>S</sub> = −3 V"],fig=[1],src="[6-4]")
q("易_ch6+模擬電子+8+A","如圖(6)所示電路，已知K = 0.75 mA/V<sup>2</sup>，臨界電壓V<sub>t</sub> = 2 V，I<sub>D</sub> = 3 mA，求電阻R<sub>S</sub>為何？",
 ["1kΩ","1.5kΩ","2kΩ","2.5kΩ"],fig=[2,4],src="[6-4]")
q("易_ch6+模擬電子+9+C","如圖(7)為P通道E-MOSFET的汲極回授式偏壓電路，若K = 2 mA/V<sup>2</sup>且V<sub>t</sub> = −2 V，則下列敘述何者正確？",
 ["閘源極電壓V<sub>GS</sub> = −6 V","汲極電流I<sub>D</sub> = 6 mA","直流工作點Q(V<sub>SDQ</sub>, I<sub>DQ</sub>) = (4V, 8mA)","電路消耗225mW"],fig=[1],src="[6-4]")
q("易_ch6+歷屆+18+C","如圖(9)所示電路，其中MOSFET的參數K = 0.5 mA/V<sup>2</sup>、臨界電壓（threshold voltage）V<sub>th</sub> = 2 V。若其汲極電流I<sub>D</sub> = 0.5 mA，則電阻R<sub>S</sub>值應為多少？",
 ["500Ω","1kΩ","2kΩ","3kΩ"],fig=[2],src="[6-4][105統測]")
q("難_ch6+實習+7+B","關於金氧半場效電晶體（MOSFET）放大電路常見之三種基本架構，包含：共源極（Common Source）、共汲極（Common Drain）、共閘極（Common Gate），則下列敘述何者正確？",
 ["共源極放大電路中，輸入電壓信號經由閘極送入，輸出電壓信號經由汲極取出，且輸出與輸入電壓信號必定會同相位",
  "共閘極放大電路中，輸出與輸入電壓信號之相位接近，且具有較低之輸入阻抗",
  "共汲極放大電路中，具有低輸入阻抗，且電壓增益大於1",
  "共汲極放大電路中，具有高輸入阻抗與低輸出阻抗，可適用於阻抗匹配之應用，且輸出電壓信號與輸入電壓信號相位差約180°"],src="[6-4][106統測]")
q("難_ch6+實習+9+D","有關接面場效電晶體（JFET）與金屬氧化物半導體場效電晶體（MOSFET），下列敘述何者錯誤？",
 ["使用JFET與MOSFET作為放大器時，閘極（G）沒有電流流入",
  "JFET的閘極（G）與源極（S）接腳之間如同PN接面二極體，具有單向導通特性，可用三用電表判斷通道是N型還是P型",
  "空乏型MOSFET在閘極未加偏壓（V<sub>GS</sub> = 0）時，源極（S）與汲極（D）接腳之間如同電阻，具有雙向導通特性",
  "N通道增強型MOSFET在導通時，電流由源極（S）流向汲極（D）"],src="[6-1][109統測]")
q("難_ch6+歷屆+11+B","下列對於D-MOSFET的特性敘述何者正確？",
 ["V<sub>GS</sub>接近截止（cut-off）電壓時，汲極與源極間的崩潰電壓比在V<sub>GS</sub> = 0 V時為大","在室溫附近，溫度愈高時，有較小的汲極電流",
  "通道寬度愈窄，夾止（pinch-off）電壓愈大","P通道接面場效電晶體的高電位在汲極端"],src="[6-2][統測]")
q("難_ch6+歷屆+15+D","某N通道空乏型MOSFET之截止電壓V<sub>GS(off)</sub> = −4 V；若此MOSFET工作於夾止區，閘極對源極電壓V<sub>GS</sub>為0V時汲極電流為12mA，則當閘極對源極電壓為−2V時汲極電流為何？",
 ["8mA","6mA","5mA","3mA"],src="[6-2][103統測]")
q("難_ch6+歷屆+24+C","有關各種N通道場效電晶體偏壓於飽和區（定電流區）工作，下列敘述何者正確？",
 ["V<sub>GS</sub>皆需大於零才可使汲極端流入電流正常操作（I<sub>D</sub> > 0）","V<sub>GS</sub>小於零皆可使汲極端流入電流正常操作（I<sub>D</sub> > 0）",
  "FET內部通道靠近汲極處形成之通道較窄","FET內部通道靠近汲極處形成之空乏區較窄"],src="[6-2][109統測]")
q("難_ch6+歷屆+27+B","某N通道增強型MOSFET之臨界電壓（threshold voltage）V<sub>T</sub> = 2 V，當工作於飽和區且閘-源極間電壓V<sub>GS</sub> = 4 V時，汲極電流為4mA；若V<sub>GS</sub> = 5 V，則汲極電流為何？",
 ["11mA","9mA","7mA","5mA"],src="[6-3][110統測]")
