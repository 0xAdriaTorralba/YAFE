using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class TabGroupPage0 : MonoBehaviour
{

    // UI tokens (YAFE.UI.UIStyle).
    private Color selectedColor = YAFE.UI.UIStyle.AccentStrong;
    private Color hoverColor = YAFE.UI.UIStyle.HoverFill;
    private Color idleColor = YAFE.UI.UIStyle.Surface;

    public List<TabButtonPage0> tabButtons;

   // public Sprite tabIdle, tabHover, tabActive;
    
    public TabButtonPage0 selectedTab;

    public List<GameObject> objectsToSwap;

    private InterfaceController interfaceController;


    void Awake(){
        //interfaceController = GameObject.FindGameObjectWithTag("InterfaceController").GetComponent<InterfaceController>();

        
    }

    void Start(){
        ResetPages();
        objectsToSwap[objectsToSwap.Count-1].SetActive(true);

    }
    public void Suscribe (TabButtonPage0 button){
        if (tabButtons == null){
            tabButtons = new List<TabButtonPage0>();
        }

        tabButtons.Add(button);
    }

    public void OnTabEnter(TabButtonPage0 button){
        ResetTabs();
        if (selectedTab == null || button != selectedTab){
            button.GetComponent<Image>().color = hoverColor;
        }
        
    }

    public void OnTabExit(TabButtonPage0 button){
        ResetTabs();
        if (button != selectedTab || selectedTab == null){
            button.GetComponent<Image>().color = idleColor;
        }
    }

    public void OnTabSelected(TabButtonPage0 button){
        if (selectedTab != null && button == selectedTab){
            selectedTab = null;
            ResetPages();
            button.GetComponent<Image>().color = hoverColor;
            objectsToSwap[objectsToSwap.Count-1].SetActive(true);
            return;
        }
        objectsToSwap[0].SetActive(false);

        selectedTab = button;
        ResetTabs();
        ResetPages();
        button.GetComponent<Image>().color = selectedColor;
        int index = button.transform.GetSiblingIndex();
        for (int i = 0; i < objectsToSwap.Count; i++){
            if (i == index){
                objectsToSwap[i].SetActive(true);
                if (index == objectsToSwap.Count - 1){
                   //interfaceController.RestartDrawingCoroutines();
                }
            }else{
                objectsToSwap[i].SetActive(false);
                
            }

            
        }
    }

    public void ResetPages(){
        for (int i = 0; i < objectsToSwap.Count; i++){
            objectsToSwap[i].SetActive(false);
            //interfaceController.StopAllDrawingCoroutines();
        }
    }

    public void ResetTabs(){
        foreach(TabButtonPage0 button in tabButtons){
            if (selectedTab != null && selectedTab == button){ 
                continue; 
            }
            button.GetComponent<Image>().color = idleColor;
        }

        
    }

}
