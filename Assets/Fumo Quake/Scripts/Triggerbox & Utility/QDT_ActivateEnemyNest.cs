using rinCore;
using System.Collections.Generic;
using UnityEngine;

namespace FumoQuake
{
    public interface IQuakeDeathTrigger
    {
        public void Run(QuakeEnemy sender);
    }
    public class QDT_ActivateEnemyNest : MonoBehaviour, IQuakeDeathTrigger, IHierarchyComponentColor
    {
        public Color LabelColor => ColorHelper.Raw.PastelOrange.Opacity(50);
        [SerializeField] List<Transform> activationNests = new();
        [SerializeField, Range(0.25f, 5f)] float delay = 0.25f;
        public void Run(QuakeEnemy sender)
        {
            foreach (var item in activationNests)
            {
                if (item == null)
                {
                    continue;
                }
                QuakeController.ActivateEnemyNestWithPortalEffect(item, delay);
            }
        }
    }
}
