using UnityEngine;
using Zolantris.ModUtils;

namespace Eldritch.Core
{
  public class ComponentAITest : MonoBehaviour
  {
    public void Update()
    {
      Hello();
    }
    public void Hello()
    {
      LoggerProvider.LogDebugDebounced("hello world");
    }
  }
}
