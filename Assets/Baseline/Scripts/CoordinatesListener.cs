using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class CoordinatesListener : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler, IPointerExitHandler
{
    private double x, y;

    private bool isPointerIn = false;

    private Coroutine coroutine;

    private RectTransform _screenRectTransform;

    void Awake(){
        _screenRectTransform = GetComponent<RectTransform>();
    }

    public void OnPointerClick(PointerEventData eventData){
        
    }

    public void OnPointerEnter(PointerEventData eventData){
        isPointerIn = true;
        try{
            StopCoroutine(coroutine);
        }catch{}
        coroutine = StartCoroutine(UpdatePosition(eventData));
    }

    private IEnumerator UpdatePosition(PointerEventData eventData){
        while(isPointerIn){
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_screenRectTransform, eventData.position, Camera.main, out Vector2 localClick); 
            // Units of the whole square view: the UI Toolkit shell can show a crop of it (YAFE.UI.ViewCrop).
            Rect full = YAFE.UI.ViewCrop.FullRect(_screenRectTransform.rect, YAFE.UI.ViewCrop.Get(this));
            x = (int)(localClick.x - full.xMin);
            y = (int)(localClick.y - full.yMin);
            yield return null;
        }
    }

    public bool getIsPointerIn(){
        return this.isPointerIn;
    }

    public void OnPointerExit(PointerEventData eventData){
        isPointerIn = false;
    }

    public double getX(){
        return this.x;
    }

    public double getY(){
        return this.y;
    }

}
